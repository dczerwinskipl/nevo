using Microsoft.Extensions.DependencyInjection.Extensions;
using NEvo.Core;
using NEvo.EntityFramework.Transactions;
using NEvo.Messaging.EntityFramework;
using NEvo.Messaging.Outbox;

namespace Microsoft.Extensions.DependencyInjection;

public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Forwards to <c>AddEntityFrameworkTransactions(configure)</c>, which registers the coordinator, <see cref="EfTransactionProvider"/>
    /// and the transaction engine. Kept so existing registrations keep working.
    /// </summary>
    public static IServiceCollection AddEntityFrameworkMessageTransactions(
        this IServiceCollection services,
        Action<EfTransactionBuilder>? configure = null)
    {
        Check.Null(services);
        return services.AddEntityFrameworkTransactions(configure);
    }

    /// <summary>
    /// Single-DbContext shorthand: forwards to <c>AddEntityFrameworkTransactions&lt;TDbContext&gt;(storeKey)</c>.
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
        services.TryAddScoped<IOutboxDeliveryStore>(sp => new EntityFrameworkOutboxDeliveryStore(
            sp.GetRequiredService<IOutboxDbContext>(),
            sp.GetService<IEfTransactionCoordinator>(),
            sp.GetService<TimeProvider>()));
        services.TryAddScoped<IOutboxDbContext>(sp => sp.GetRequiredService<TDbContext>());
        return services;
    }
}
