using Microsoft.Extensions.DependencyInjection.Extensions;
using NEvo.Messaging.EntityFramework;

namespace Microsoft.Extensions.DependencyInjection;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddEntityFrameworkInbox<TDbContext>(this IServiceCollection services) where TDbContext : DbContext, IInboxDbContext
    {
        services.TryAddScoped<IMessageInbox, EntityFrameworkMessageInbox>();
        services.TryAddScoped<IInboxDbContext>(sp => sp.GetRequiredService<TDbContext>());
        return services;
    }

    public static IServiceCollection AddEntityFrameworkOutbox<TDbContext>(this IServiceCollection services) where TDbContext : DbContext, IOutboxDbContext
    {
        services.TryAddScoped<IMessageOutbox, EntityFrameworkMessageOutbox>();
        services.TryAddScoped<IOutboxDbContext>(sp => sp.GetRequiredService<TDbContext>());
        return services;
    }
}
