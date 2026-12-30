using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using NEvo.Ddd;
using NEvo.Messaging.Events;
using NEvo.Messaging.Handling;
using NEvo.Messaging.Outbox;
using NEvo.Messaging.Transactions;
using NEvo.Transactions;

namespace NEvo.Messaging.Ddd;

/// <summary>Carries no settings: validating it at start runs <see cref="DomainEventStartupValidator"/>.</summary>
internal sealed class DomainEventStartup;

/// <summary>
/// Finds the set-ups that would lose, leak or detach a domain event, and reports all of them at once. A Generic Host runs
/// it at start; without one the first dispatch does.
/// </summary>
internal sealed class DomainEventStartupValidator : IValidateOptions<DomainEventStartup>
{
    private readonly Lazy<DomainEventConfigurationException?> _error;

    public DomainEventStartupValidator(
        IEnumerable<IMessageHandlerProvider> handlerProviders,
        DomainEventOptions options,
        IServiceProviderIsService registeredServices,
        IServiceProvider services)
    {
        _error = new(() =>
        {
            var errors = FindErrors(handlerProviders, options, registeredServices, services).Distinct().ToList();
            return errors.Count == 0
                ? null
                : new DomainEventConfigurationException(string.Join(Environment.NewLine, errors));
        });
    }

    public DomainEventConfigurationException? Error => _error.Value;

    public ValidateOptionsResult Validate(string? name, DomainEventStartup options)
        => Error is { } error ? throw error : ValidateOptionsResult.Success;

    private static IEnumerable<string> FindErrors(
        IEnumerable<IMessageHandlerProvider> handlerProviders,
        DomainEventOptions options,
        IServiceProviderIsService registeredServices,
        IServiceProvider services)
    {
        var transactions = services.GetService<TransactionalMessagingOptions>();
        var handlers = handlerProviders
            .SelectMany(provider => provider.GetMessageHandlers().Values)
            .SelectMany(registered => registered)
            .Select(handler => handler.HandlerDescription);

        foreach (var handler in handlers)
        {
            var messageType = handler.MessageType;
            if (typeof(Event).IsAssignableFrom(messageType) && typeof(IDomainEvent).IsAssignableFrom(messageType))
            {
                yield return $"'{handler.HandlerType.FullName}' handles the domain event '{messageType.FullName}' as a message. "
                             + "Remove ': Event' from the event and implement IDomainEventHandler<T>.";
            }

            if (!messageType.IsGenericType || messageType.GetGenericTypeDefinition() != typeof(DomainEventMessage<>))
            {
                continue;
            }

            var eventType = messageType.GetGenericArguments()[0];
            if (eventType.IsAbstract || eventType.IsInterface)
            {
                yield return $"'{handler.HandlerType.FullName}' handles '{eventType.FullName}', which is abstract or an interface. "
                             + "A handler is found by the exact type of the event, so it would never run.";
            }

            var declared = TransactionalMetadata.Get(handler.HandlerType, handler.Method)?.Propagation;
            var configured = transactions is not null && transactions.TryGetHandlerRule(handler.HandlerType, out var rule)
                ? rule.Propagation
                : (TransactionPropagation?)null;
            foreach (var propagation in new[] { declared, configured })
            {
                if (propagation is TransactionPropagation.RequiresNew or TransactionPropagation.Suppress)
                {
                    yield return $"'{handler.HandlerType.FullName}' asks for {propagation}. "
                                 + "A domain event is handled in the transaction of its command.";
                }
            }
        }

        var routes = services.GetService<IOptions<OutboxDeliveryOptions>>()?.Value.Routes.Keys ?? [];
        foreach (var route in routes.Where(type => typeof(IDomainEvent).IsAssignableFrom(type)))
        {
            yield return $"The outbox has a route for the domain event '{route.FullName}'. A domain event never leaves its "
                         + "bounded context: route the integration event of its mapper.";
        }

        if (options is { AggregatesCollectEvents: true, RequireUndispatchedEventCheck: true }
            && !registeredServices.IsService(typeof(IDomainEventCheckMarker)))
        {
            yield return "There is no check for undispatched domain events: call AddDomainEventCheck<TDbContext>() "
                         + "(NEvo.Ddd.EntityFramework) or AddCustomDomainEventCheck<TValidator>(), or set "
                         + "DomainEventOptions.RequireUndispatchedEventCheck = false.";
        }
    }
}
