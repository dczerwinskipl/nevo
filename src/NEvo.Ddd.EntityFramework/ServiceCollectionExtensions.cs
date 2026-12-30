using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using NEvo.Core;
using NEvo.Ddd;
using NEvo.Ddd.EntityFramework;
using NEvo.Transactions.Extensibility;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>Registrations of <c>NEvo.Ddd.EntityFramework</c>.</summary>
public static class DomainEventCheckServiceCollectionExtensions
{
    /// <summary>
    /// Fails a NEvo transaction before it commits when an aggregate stored by <typeparamref name="TDbContext"/> still has
    /// domain events. Call it for every context that stores such aggregates; the context must take part in NEvo transactions
    /// (<c>AddTransactionalDbContext</c>). Pooled contexts are not supported. Calling it again does nothing.
    /// </summary>
    public static IServiceCollection AddDomainEventCheck<TDbContext>(this IServiceCollection services)
        where TDbContext : DbContext
    {
        Check.Null(services);

        var registration = new DomainEventCheckRegistration(typeof(TDbContext));
        if (services.Any(d => registration.Equals(d.ImplementationInstance)))
        {
            return services;
        }

        services.AddSingleton(registration);
        services.ConfigureDbContext<TDbContext>(options => options.AddInterceptors(AggregateSaveInterceptor.Instance));
        services.TryAddSingleton<IDomainEventCheckMarker, DomainEventCheckMarker>();
        services.TryAddEnumerable(ServiceDescriptor.Scoped<ITransactionValidator, UndispatchedDomainEventsValidator>());
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IValidateOptions<DomainEventCheckStartup>, DomainEventCheckStartupValidator>());
        services.AddOptions<DomainEventCheckStartup>().ValidateOnStart();
        return services;
    }
}
