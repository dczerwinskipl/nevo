using Microsoft.Extensions.Logging;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using NEvo.Core;
using NEvo.EntityFramework.Transactions;
using NEvo.Messaging.EntityFramework;
using NEvo.Messaging.Operations;
using NEvo.Messaging.Outbox;
using NEvo.Messaging.Publishing.External;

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
            sp.GetService<TimeProvider>(),
            sp.GetService<ILogger<EntityFrameworkOutboxDeliveryStore>>()));
        services.TryAddScoped<IOutboxDbContext>(sp => sp.GetRequiredService<TDbContext>());
        return services;
    }

    /// <summary>
    /// Storage, publishing and the background worker for delivery to several receivers; replaces <c>AddOutbox()</c> and
    /// <c>AddEntityFrameworkOutbox&lt;TDbContext&gt;()</c>. An own <see cref="IExternalMessagePublishStrategy"/> or
    /// <see cref="IOutboxDeliveryStore"/> that is registered first is kept. The worker sends through the
    /// registered <see cref="IOutboxTransport"/>s; the host does not start when a route has none.
    /// </summary>
    public static IServiceCollection AddEntityFrameworkOutboxDelivery<TDbContext>(
        this IServiceCollection services,
        Action<OutboxDeliveryOptions>? configure = null)
        where TDbContext : DbContext, IOutboxDbContext
    {
        Check.Null(services);
        services.AddEntityFrameworkOutbox<TDbContext>();

        // The strategy of AddOutbox() is the package's default, not an own one: it gives way, whichever call came first.
        foreach (var descriptor in services.Where(d => d.ServiceType == typeof(IExternalMessagePublishStrategy)
                     && !d.IsKeyedService && d.ImplementationType == typeof(OutboxMessagePublishStrategy)).ToList())
        {
            services.Remove(descriptor);
        }

        services.TryAddScoped<IExternalMessagePublishStrategy, OutboxDeliveryPublishStrategy>();

        var options = services.AddOptions<OutboxDeliveryOptions>().ValidateOnStart();
        if (configure is not null)
        {
            options.Configure(configure);
        }

        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<OutboxDeliveryOptions>, OutboxDeliveryOptionsValidator>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<EfOutboxDeliveryStartup>, EfOutboxDeliveryStartupValidator>());
        services.AddOptions<EfOutboxDeliveryStartup>().ValidateOnStart();

        services.TryAddSingleton<OutboxDeliveryProcessor>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, OutboxDeliveryHostedService>());
        return services;
    }

    /// <summary>
    /// Registers the EF Core store for repeatable operations (<see cref="IOperationStore"/>) and its bounded hourly
    /// cleanup service. Pair with <c>AddOperations()</c> and <c>AddEntityFrameworkTransactions</c>.
    /// </summary>
    public static IServiceCollection AddEntityFrameworkOperations<TDbContext>(this IServiceCollection services)
        where TDbContext : DbContext, IOperationDbContext
    {
        Check.Null(services);
        services.TryAddScoped<IOperationDbContext>(sp => sp.GetRequiredService<TDbContext>());
        services.TryAddScoped<IOperationStore>(sp => new EntityFrameworkOperationStore(
            sp.GetRequiredService<IOperationDbContext>(),
            sp.GetService<IEfTransactionCoordinator>()));
        services.TryAddSingleton<TimeProvider>(TimeProvider.System);
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, OperationCleanupHostedService>());
        return services;
    }
}
