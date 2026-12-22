using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using NEvo.Audit;
using NEvo.Audit.EntityFramework;
using NEvo.Audit.Extensibility;
using NEvo.Core;
using NEvo.EntityFramework.Transactions;

namespace Microsoft.Extensions.DependencyInjection;

public static class AuditEntityFrameworkServiceCollectionExtensions
{
    /// <summary>
    /// Adds the audit log of <typeparamref name="TContext"/>, bound to the transactional store key under which the context is
    /// registered with <c>AddEntityFrameworkTransactions</c> (register that first). Installs the audit interceptors on the
    /// context and on every <c>TrackChangesIn</c> context through <c>ConfigureDbContext</c>; the host's <c>AddDbContext</c> call
    /// stays unchanged. Relational providers only; not for pooled contexts.
    /// </summary>
    public static NevoAuditBuilder AddEntityFrameworkLog<TContext>(
        this NevoAuditBuilder builder, Action<EntityFrameworkAuditLogBuilder<TContext>>? configure = null)
        where TContext : DbContext
    {
        Check.Null(builder);
        var services = builder.Services;

        var registry = services.FirstOrDefault(d => d.ServiceType == typeof(EfStoreRegistry))?.ImplementationInstance as EfStoreRegistry;
        var storeKey = registry?.FindStoreKey(typeof(TContext))
            ?? throw new AuditConfigurationException(
                $"'{typeof(TContext).Name}' is not registered with AddEntityFrameworkTransactions; register it (with its store key) before adding its audit log.");

        var log = new EfAuditLog(storeKey, typeof(TContext));
        configure?.Invoke(new EntityFrameworkAuditLogBuilder<TContext>(log));
        log.Installers.Add(s => s.ConfigureDbContext<TContext>((sp, options) => options.AddInterceptors(log.InterceptorFor(sp))));

        builder.AddStore(
            new AuditStoreRegistration(storeKey, log.RequireRecords),
            sp => new EfAuditStore<TContext>(log, sp, sp.GetRequiredService<TimeProvider>()));
        services.AddSingleton(log);
        foreach (var install in log.Installers)
        {
            install(services);
        }

        services.TryAddSingleton<IValidateOptions<EfAuditLogStartup>>(sp =>
            new EfAuditLogValidator(sp.GetServices<EfAuditLog>(), registry!, sp));
        services.AddOptions<EfAuditLogStartup>().ValidateOnStart();
        return builder;
    }
}

/// <summary>Marker options whose validation checks the EF audit logs at startup (<c>ValidateOnStart</c>).</summary>
internal sealed class EfAuditLogStartup;

internal sealed class EfAuditLogValidator(IEnumerable<EfAuditLog> logs, EfStoreRegistry registry, IServiceProvider services)
    : IValidateOptions<EfAuditLogStartup>
{
    public ValidateOptionsResult Validate(string? name, EfAuditLogStartup options)
    {
        var errors = new List<string>();

        // A coordinator-enlisted context resolves EfConnectionScope, which is IAsyncDisposable only; it holds no connection here
        // (no I/O), so disposal completes synchronously.
        var scope = services.CreateAsyncScope();
        try
        {
            Collect(scope.ServiceProvider, errors);
        }
        finally
        {
            scope.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }

        if (errors.Count > 0)
        {
            throw new AuditConfigurationException("The EF audit configuration is rejected:" + Environment.NewLine + string.Join(Environment.NewLine, errors));
        }

        return ValidateOptionsResult.Success;
    }

    private void Collect(IServiceProvider scopedServices, List<string> errors)
    {
        foreach (var log in logs)
        {
            if (log.Exemptions.Count > 0 && !log.RequireAuditedOperation)
            {
                errors.Add($"Store '{Display(log.StoreKey)}': AllowOutsideOperation needs RequireAuditedOperation(); without it row 6 admits every write and the exemption is dead code.");
            }

            foreach (var contextType in log.AllContexts)
            {
                if (registry.FindStoreKey(contextType) != log.StoreKey)
                {
                    errors.Add($"'{contextType.Name}' is tracked by the log of store '{Display(log.StoreKey)}' but is not enlisted on that store.");
                    continue;
                }

                DbContext context;
                try
                {
                    context = (DbContext)scopedServices.GetRequiredService(contextType);
                }
                catch (Exception exception)
                {
                    errors.Add($"'{contextType.Name}' could not be resolved: {exception.Message}");
                    continue;
                }

                if (contextType == log.ContextType && context.Model.FindEntityType(typeof(AuditRecord)) is not { } audit)
                {
                    errors.Add($"'{contextType.Name}' has no audit entity: call modelBuilder.ApplyNevoAudit() in OnModelCreating.");
                }
            }

            foreach (var recorded in log.Recorded)
            {
                var entityType = log.AllContexts
                    .Select(t => ((DbContext)scopedServices.GetRequiredService(t)).Model.FindEntityType(recorded.EntityType))
                    .FirstOrDefault(e => e is not null);
                if (entityType is null)
                {
                    errors.Add($"RecordChangesOf<{recorded.EntityType.Name}>: the entity is not mapped by any tracked context of store '{Display(log.StoreKey)}'.");
                }
                else if (entityType.FindPrimaryKey() is null)
                {
                    errors.Add($"RecordChangesOf<{recorded.EntityType.Name}>: a keyless entity type cannot be recorded.");
                }
            }
        }
    }

    private static string Display(string key) => string.IsNullOrEmpty(key) ? "(default)" : key;
}
