using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NEvo.Audit;
using NEvo.Audit.Extensibility;
using NEvo.Audit.Internal;
using NEvo.Core;
using NEvo.Transactions;
using NEvo.Transactions.Extensibility;

namespace Microsoft.Extensions.DependencyInjection;

public sealed class NevoAuditBuilder
{
    internal NevoAuditBuilder(IServiceCollection services, AuditOptions options)
    {
        Services = services;
        Options = options;
    }

    public IServiceCollection Services { get; }

    internal AuditOptions Options { get; }

    public NevoAuditBuilder Configure(Action<AuditOptions> configure)
    {
        Check.Null(configure);
        configure(Options);
        return this;
    }

    /// <summary>
    /// Registers the log of one store (for store adapters): its singleton registration and the scoped adapter. Two logs cannot
    /// share a store.
    /// </summary>
    public NevoAuditBuilder AddStore(AuditStoreRegistration registration, Func<IServiceProvider, IAuditStore> factory)
    {
        Check.Null(registration);
        Check.Null(factory);
        var stores = Services.Where(d => d.ServiceType == typeof(AuditStores)).Select(d => d.ImplementationInstance).OfType<AuditStores>().Single();
        stores.Add(registration);
        Services.AddScoped(factory);
        return this;
    }
}

public static class AuditServiceCollectionExtensions
{
    /// <summary>
    /// Registers NEvo.Audit: <see cref="IAuditedExecutor"/>, <see cref="IAuditLog"/>, the outcome observer and failure writer.
    /// Idempotent. Calls <c>AddTransactionalExecution()</c>. Store adapters (<c>AddEntityFrameworkLog</c>) and integrations
    /// (<c>AddMessageAudit</c>) extend <see cref="NevoAuditBuilder"/>. Register the health check with
    /// <c>AddHealthChecks().AddCheck&lt;NevoAuditHealthCheck&gt;(NevoAuditHealthCheck.Name)</c>.
    /// </summary>
    public static IServiceCollection AddNevoAudit(this IServiceCollection services, Action<NevoAuditBuilder> configure)
    {
        Check.Null(services);
        Check.Null(configure);

        var options = services.FirstOrDefault(d => d.ServiceType == typeof(AuditOptions))?.ImplementationInstance as AuditOptions;
        if (options is null)
        {
            options = new AuditOptions();
            AuditRedaction.Track(options);
            services.AddSingleton(options);
            services.AddSingleton<IOptions<AuditOptions>>(Options.Options.Create(options));
            services.AddSingleton(new AuditStores());
            services.AddTransactionalExecution();
            services.TryAddSingleton(TimeProvider.System);
            services.TryAddSingleton<AuditHealth>();
            services.TryAddSingleton<NevoAuditHealthCheck>();
            services.TryAddSingleton(sp => new AuditFailureWriter(
                sp.GetRequiredService<IServiceScopeFactory>(),
                sp.GetRequiredService<IOptions<AuditOptions>>(),
                sp.GetRequiredService<TimeProvider>(),
                sp.GetRequiredService<AuditHealth>(),
                sp.GetService<ILoggerFactory>()));
            services.TryAddSingleton(sp => new AuditRuntime(
                sp.GetRequiredService<TimeProvider>(),
                sp.GetRequiredService<IOptions<AuditOptions>>(),
                sp.GetRequiredService<TransactionalOptions>(),
                sp.GetRequiredService<AuditStores>(),
                sp.GetRequiredService<AuditFailureWriter>(),
                sp.GetService<ILoggerFactory>()));
            services.TryAddSingleton(sp => new AuditOutcomeObserver(sp.GetRequiredService<AuditRuntime>(), sp.GetService<ILoggerFactory>()));
            services.AddSingleton<IExecutionLifecycleObserver>(sp => sp.GetRequiredService<AuditOutcomeObserver>());
            services.TryAddSingleton<IAuditChangeSink>(sp => new AuditChangeSink(sp.GetRequiredService<IExecutionScopeAccessor>()));
            services.TryAddScoped<IAuditLog>(sp => new AuditLog(sp.GetRequiredService<IExecutionScopeAccessor>()));
            services.TryAddScoped<IAuditedExecutor>(sp => new AuditedExecutor(sp, sp.GetRequiredService<AuditRuntime>()));
        }

        configure(new NevoAuditBuilder(services, options));
        return services;
    }
}
