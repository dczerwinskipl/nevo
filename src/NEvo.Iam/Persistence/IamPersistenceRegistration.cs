using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NEvo.EntityFramework.Transactions;
using NEvo.Iam.Guards;

namespace NEvo.Iam.Persistence;

internal static class IamPersistenceRegistration
{
    public static void Register(IServiceCollection services, IamRegistrationState state, Action<DbContextOptionsBuilder> configure)
    {
        var configurationsBefore = services
            .Where(d => d.ServiceType == typeof(IDbContextOptionsConfiguration<IamDbContext>))
            .ToHashSet();
        var options = ServiceDescriptor.Singleton(sp => BuildOptions(sp, configure));
        services.Add(options);
        state.OptionsDescriptor = options;

        // The NEvo.EntityFramework commit-ownership interceptor is installed through ConfigureDbContext (applied in BuildOptions).
        services.AddEntityFrameworkTransactions(builder => builder.AddDbContext<IamDbContext>(IamPersistence.StoreKey));

        // The one admission decision of IamDbContext is NEvo.Audit.EntityFramework's (audit.md §4.2, §9). IAM adds its rules to it:
        // every write needs an audited operation, no raw SQL, protocol-state changes inside an operation never count toward
        // completeness (registered by the identity module through IamBuilder), and the protocol rules as one exemption (row 7).
        services.AddNevoAudit(audit => audit.AddEntityFrameworkLog<IamDbContext>(log =>
        {
            log.RequireAuditedOperation().RejectRawSql().AllowOutsideOperation<IamProtocolExemption>();
            state.Log = log;
        }));

        // The options configurations NEvo registered for this context (ownership and audit); startup row 7 rejects any other.
        state.NevoOptionsConfigurations = services
            .Where(d => d.ServiceType == typeof(IDbContextOptionsConfiguration<IamDbContext>) && !configurationsBefore.Contains(d))
            .ToHashSet();

        var context = ServiceDescriptor.Scoped(CreateEnlisted);
        services.Add(context);
        state.ContextDescriptor = context;

        services.TryAddSingleton<IDbContextFactory<IamDbContext>, IamReadOnlyDbContextFactory>();
    }

    private static DbContextOptions<IamDbContext> BuildOptions(IServiceProvider services, Action<DbContextOptionsBuilder> configure)
    {
        var builder = new DbContextOptionsBuilder<IamDbContext>();
        configure(builder);

        // NEvo's own options configuration of this context: the commit-ownership interceptor and the audit interceptors.
        foreach (var configuration in services.GetServices<IDbContextOptionsConfiguration<IamDbContext>>())
            configuration.Configure(services, builder);

        builder.ReplaceService<IModelCacheKeyFactory, IamModelCacheKeyFactory>();
        ((IDbContextOptionsBuilderInfrastructure)builder).AddOrUpdateExtension(
            new IamModelExtension(services.GetServices<IIamModelContributor>().ToArray()));
        return builder.Options;
    }

    /// <summary>One instance per DI scope, enlisted under <see cref="IamPersistence.StoreKey"/> as <c>AddTransactionalDbContext</c> does.</summary>
    private static IamDbContext CreateEnlisted(IServiceProvider services)
    {
        var coordinator = services.GetRequiredService<IEfTransactionCoordinator>();
        var context = new IamDbContext(services.GetRequiredService<DbContextOptions<IamDbContext>>());
        try
        {
            coordinator.EnlistDbContext(context, IamPersistence.StoreKey);
            context.EnlistedStoreKey = IamPersistence.StoreKey;
        }
        catch
        {
            context.Dispose();
            throw;
        }

        return context;
    }
}

/// <summary>Read-only, non-enlisted instances (access provider, audit queries); the audit admission rejects any write on them.</summary>
internal sealed class IamReadOnlyDbContextFactory(DbContextOptions<IamDbContext> options) : IDbContextFactory<IamDbContext>
{
    public IamDbContext CreateDbContext() => new(options) { IsReadOnly = true };
}
