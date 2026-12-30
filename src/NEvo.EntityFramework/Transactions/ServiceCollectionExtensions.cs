using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NEvo.Core;
using NEvo.EntityFramework.Transactions;
using NEvo.Transactions;
using NEvo.Transactions.Extensibility;

namespace Microsoft.Extensions.DependencyInjection;

public static partial class ServiceCollectionExtensions
{
    /// <summary>
    /// Registers reusable EF transaction coordination for a single <typeparamref name="TDbContext"/>
    /// (works with <c>AddDbContext</c>, <c>AddDbContextPool</c> and Aspire registrations): the coordinator,
    /// <see cref="EfTransactionProvider"/> and, through <c>AddTransactionalExecution()</c>, <see cref="ITransactionalExecutor"/>.
    /// </summary>
    public static IServiceCollection AddEntityFrameworkTransactions<TDbContext>(
        this IServiceCollection services,
        string? storeKey = null)
        where TDbContext : DbContext =>
        services.AddEntityFrameworkTransactions(builder => builder.AddDbContext<TDbContext>(storeKey));

    /// <summary>
    /// Registers reusable EF transaction coordination; additive across calls. Every call adds its store registrations, while the
    /// coordinator and the <see cref="ITransactionProvider"/> adapter are registered once (TryAdd), so a consumer can still override
    /// either. Calls <c>AddTransactionalExecution()</c>.
    /// </summary>
    public static IServiceCollection AddEntityFrameworkTransactions(
        this IServiceCollection services,
        Action<EfTransactionBuilder>? configure = null)
    {
        Check.Null(services);

        var registry = services.GetOrAddRegistry();
        configure?.Invoke(new EfTransactionBuilder(registry, services));

        services.TryAddEnumerable(ServiceDescriptor.Singleton<ITransactionalStoreEntityTypes, EfStoreEntityTypes>(
            sp => new EfStoreEntityTypes(sp.GetRequiredService<EfStoreRegistry>(), sp)));
        services.TryAddScoped<IEfConnectionScope>(sp =>
            new EfConnectionScope(sp, sp.GetRequiredService<EfStoreRegistry>()));
        services.TryAddScoped<IEfTransactionCoordinator>(sp =>
            new EfTransactionCoordinator(sp, sp.GetRequiredService<EfStoreRegistry>(), sp.GetRequiredService<IEfConnectionScope>()));
        services.TryAddScoped<ITransactionProvider>(sp => new EfTransactionProvider(
            sp.GetRequiredService<IEfTransactionCoordinator>(),
            sp.GetService<TransactionalOptions>()?.Retry,
            sp.GetRequiredService<EfStoreRegistry>().IsTransientByRule));
        services.AddTransactionalExecution();
        return services;
    }

    /// <summary>Registers a scoped shared <see cref="DbConnection"/> factory for a logical store.</summary>
    public static IServiceCollection AddEntityFrameworkSharedConnection(
        this IServiceCollection services,
        Func<IServiceProvider, DbConnection> connectionFactory,
        string? storeKey = null) =>
        services.AddEntityFrameworkTransactions(builder => builder.AddSharedConnection(connectionFactory, storeKey));

    /// <summary>
    /// Registers an independent module DbContext bound to the store's shared connection, auto-enlisted
    /// in the active transaction whenever it is resolved.
    /// </summary>
    public static IServiceCollection AddTransactionalDbContext<TDbContext>(
        this IServiceCollection services,
        Action<IServiceProvider, DbConnection, DbContextOptionsBuilder> configureDbContext,
        string? storeKey = null)
        where TDbContext : DbContext
    {
        Check.Null(services);
        Check.Null(configureDbContext);

        services.AddEntityFrameworkTransactions(builder => builder.AddDbContext<TDbContext>(storeKey));
        services.AddDbContext<TDbContext>((sp, options) =>
            configureDbContext(sp, sp.GetRequiredService<IEfConnectionScope>().GetConnection(storeKey), options));

        var original = services.LastOrDefault(d => d.ServiceType == typeof(TDbContext));
        if (original is not null) services.Remove(original);
        services.Add(ServiceDescriptor.Describe(typeof(TDbContext), sp =>
        {
            var dbContext = ActivatorUtilities.CreateInstance<TDbContext>(sp);
            try
            {
                sp.GetRequiredService<IEfTransactionCoordinator>().EnlistDbContext(dbContext, storeKey);
            }
            catch
            {
                dbContext.Dispose();
                throw;
            }

            return dbContext;
        }, original?.Lifetime ?? ServiceLifetime.Scoped));
        return services;
    }

    private static EfStoreRegistry GetOrAddRegistry(this IServiceCollection services)
    {
        var existing = services.FirstOrDefault(d => d.ServiceType == typeof(EfStoreRegistry))?.ImplementationInstance as EfStoreRegistry;
        if (existing is not null) return existing;

        var registry = new EfStoreRegistry();
        services.AddSingleton(registry);
        return registry;
    }
}
