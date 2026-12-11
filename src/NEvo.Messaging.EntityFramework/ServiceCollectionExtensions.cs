using Microsoft.Extensions.DependencyInjection.Extensions;
using NEvo.Core;
using NEvo.EntityFramework.Transactions;
using NEvo.Messaging.EntityFramework;
using NEvo.Messaging.Transactions;

namespace Microsoft.Extensions.DependencyInjection;

public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Connects NEvo.Messaging's <see cref="ITransactionProvider"/> to NEvo.EntityFramework's <see cref="IEfTransactionCoordinator"/>.
    /// Repeated calls are additive: every call adds its store registrations, while the coordinator and the provider adapter
    /// are registered once (TryAdd), so a consumer can still override either.
    /// </summary>
    public static IServiceCollection AddEntityFrameworkMessageTransactions(
        this IServiceCollection services,
        Action<EfTransactionBuilder>? configure = null)
    {
        Check.Null(services);

        services.AddEntityFrameworkTransactions(configure);
        services.TryAddScoped<ITransactionProvider>(sp => new EfMessagingTransactionProvider(
            sp.GetRequiredService<IEfTransactionCoordinator>(),
            sp.GetService<TransactionalMessagingOptions>()?.Retry));
        return services;
    }

    /// <summary>
    /// Single-DbContext shorthand: registers <typeparamref name="TDbContext"/> on <paramref name="storeKey"/> for EF transaction
    /// coordination and the <see cref="ITransactionProvider"/> adapter. Additive like the builder overload.
    /// </summary>
    public static IServiceCollection AddEntityFrameworkMessageTransactions<TDbContext>(
        this IServiceCollection services,
        string? storeKey = null)
        where TDbContext : DbContext =>
        services.AddEntityFrameworkMessageTransactions(builder => builder.AddDbContext<TDbContext>(storeKey));

    public static IServiceCollection AddEntityFrameworkInbox<TDbContext>(this IServiceCollection services) where TDbContext : DbContext, IInboxDbContext
    {
        services.TryAddScoped<IMessageInbox>(sp => new EntityFrameworkMessageInbox(
            sp.GetRequiredService<IInboxDbContext>(),
            sp.GetService<IEfTransactionCoordinator>()));
        services.TryAddScoped<IInboxDbContext>(sp => sp.GetRequiredService<TDbContext>());
        return services;
    }

    public static IServiceCollection AddEntityFrameworkOutbox<TDbContext>(this IServiceCollection services) where TDbContext : DbContext, IOutboxDbContext
    {
        services.TryAddScoped<IMessageOutbox>(sp => new EntityFrameworkMessageOutbox(
            sp.GetRequiredService<IOutboxDbContext>(),
            sp.GetService<IEfTransactionCoordinator>()));
        services.TryAddScoped<IOutboxDbContext>(sp => sp.GetRequiredService<TDbContext>());
        return services;
    }
}
