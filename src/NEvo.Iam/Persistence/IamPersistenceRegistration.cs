using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NEvo.EntityFramework.Transactions;
using NEvo.Iam.Guards;
using NEvo.Transactions.Extensibility;

namespace NEvo.Iam.Persistence;

internal static class IamPersistenceRegistration
{
    public static void Register(IServiceCollection services, IamRegistrationState state, Action<DbContextOptionsBuilder> configure)
    {
        var options = ServiceDescriptor.Singleton(sp => BuildOptions(sp, configure));
        services.Add(options);
        state.OptionsDescriptor = options;

        services.AddEntityFrameworkTransactions(builder => builder.AddDbContext<IamDbContext>(IamPersistence.StoreKey, installOwnershipInterceptor: false));

        var context = ServiceDescriptor.Scoped(CreateEnlisted);
        services.Add(context);
        state.ContextDescriptor = context;

        services.TryAddSingleton<IDbContextFactory<IamDbContext>, IamReadOnlyDbContextFactory>();
    }

    private static DbContextOptions<IamDbContext> BuildOptions(IServiceProvider services, Action<DbContextOptionsBuilder> configure)
    {
        var builder = new DbContextOptionsBuilder<IamDbContext>();
        configure(builder);
        builder.AddInterceptors(IamTransactionGuard.Instance, IamTransactionOwnershipGuard.Instance, IamCommandGuard.Instance);
        builder.ReplaceService<IModelCacheKeyFactory, IamModelCacheKeyFactory>();
        ((IDbContextOptionsBuilderInfrastructure)builder).AddOrUpdateExtension(
            new IamModelExtension(services.GetServices<IIamModelContributor>().ToArray()));
        return builder.Options;
    }

    /// <summary>One instance per DI scope, enlisted under <see cref="IamPersistence.StoreKey"/> as <c>AddTransactionalDbContext</c> does.</summary>
    private static IamDbContext CreateEnlisted(IServiceProvider services)
    {
        var coordinator = services.GetRequiredService<IEfTransactionCoordinator>();
        var context = new IamDbContext(services.GetRequiredService<DbContextOptions<IamDbContext>>()) { Coordinator = coordinator, ScopeAccessor = services.GetRequiredService<IExecutionScopeAccessor>() };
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

/// <summary>Read-only, non-enlisted instances (access provider, audit queries); the guard rejects any write on them.</summary>
internal sealed class IamReadOnlyDbContextFactory(DbContextOptions<IamDbContext> options) : IDbContextFactory<IamDbContext>
{
    public IamDbContext CreateDbContext() => new(options) { IsReadOnly = true };
}
