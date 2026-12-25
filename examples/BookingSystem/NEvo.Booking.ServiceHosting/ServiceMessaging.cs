using NEvo.Booking.ServiceHosting;

namespace Microsoft.Extensions.DependencyInjection;

public static class BookingServiceMessaging
{
    /// <summary>
    /// The inbox, so that a message delivered twice changes the service once, and the outbox with its delivery, so that an event
    /// reaches another service also when that one is down for a while. The host registers <see cref="MessagingDbContext"/> on its
    /// shared connection, so that both commit together with the change of the module.
    /// </summary>
    public static IServiceCollection AddBookingServiceMessaging(this IServiceCollection services)
    {
        services.AddTransactionalMessaging();
        services.AddInbox(o => o.EnableHandlerLevel = true);
        services.AddEntityFrameworkInbox<MessagingDbContext>();
        services.AddEntityFrameworkOutboxDelivery<MessagingDbContext>();
        return services;
    }
}
