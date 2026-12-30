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
        _error = new(() => FindError(handlerProviders, options, registeredServices, services));
    }

    public DomainEventConfigurationException? Error => _error.Value;

    public ValidateOptionsResult Validate(string? name, DomainEventStartup options)
    {
        if (Error is { } error)
        {
            throw error;
        }

        return ValidateOptionsResult.Success;
    }

    private static DomainEventConfigurationException? FindError(
        IEnumerable<IMessageHandlerProvider> handlerProviders,
        DomainEventOptions options,
        IServiceProviderIsService registeredServices,
        IServiceProvider services)
    {
        var transactions = services.GetService<TransactionalMessagingOptions>();

        var errors = new List<string>();
        foreach (var handler in RegisteredHandlers(handlerProviders))
        {
            errors.AddRange(FindErrors(handler, transactions));
        }

        var routes = services.GetService<IOptions<OutboxDeliveryOptions>>()?.Value.Routes.Keys ?? [];
        errors.AddRange(FindRouteErrors(routes));
        if (IsCheckMissing(options, registeredServices))
        {
            errors.Add("There is no check for undispatched domain events: call AddDomainEventCheck<TDbContext>() "
                       + "(NEvo.Ddd.EntityFramework) or AddCustomDomainEventCheck<TValidator>(), or set "
                       + "DomainEventOptions.RequireUndispatchedEventCheck = false.");
        }

        return errors.Count == 0
            ? null
            : new DomainEventConfigurationException(string.Join(Environment.NewLine, errors.Distinct()));
    }

    private static IEnumerable<MessageHandlerDescription> RegisteredHandlers(IEnumerable<IMessageHandlerProvider> handlerProviders)
        => handlerProviders
            .SelectMany(provider => provider.GetMessageHandlers().Values)
            .SelectMany(registered => registered)
            .Select(handler => handler.HandlerDescription);

    private static IEnumerable<string> FindErrors(MessageHandlerDescription handler, TransactionalMessagingOptions? transactions)
    {
        var messageType = handler.MessageType;
        if (typeof(Event).IsAssignableFrom(messageType) && typeof(IDomainEvent).IsAssignableFrom(messageType))
        {
            yield return $"'{handler.HandlerType.FullName}' handles the domain event '{messageType.FullName}' as a message. "
                         + "Remove ': Event' from the event and implement IDomainEventHandler<T>.";
        }

        if (DomainEventOf(messageType) is not { } eventType)
        {
            yield break;
        }

        if (eventType.IsAbstract || eventType.IsInterface)
        {
            yield return $"'{handler.HandlerType.FullName}' handles '{eventType.FullName}', which is abstract or an interface. "
                         + "A handler is found by the exact type of the event, so it would never run.";
        }

        foreach (var propagation in RequestedPropagations(handler, transactions))
        {
            if (propagation is TransactionPropagation.RequiresNew or TransactionPropagation.Suppress)
            {
                yield return $"'{handler.HandlerType.FullName}' asks for {propagation}. "
                             + "A domain event is handled in the transaction of its command.";
            }
        }
    }

    /// <summary>The domain event a message carries, or null for a message that carries none.</summary>
    private static Type? DomainEventOf(Type messageType)
        => messageType.IsGenericType && messageType.GetGenericTypeDefinition() == typeof(DomainEventMessage<>)
            ? messageType.GetGenericArguments()[0]
            : null;

    /// <summary>What the attribute of the handler and the rule of the host ask for; null where one says nothing.</summary>
    private static TransactionPropagation?[] RequestedPropagations(
        MessageHandlerDescription handler, TransactionalMessagingOptions? transactions)
    {
        var declared = TransactionalMetadata.Get(handler.HandlerType, handler.Method)?.Propagation;
        TransactionPropagation? configured = null;
        if (transactions is not null && transactions.TryGetHandlerRule(handler.HandlerType, out var rule))
        {
            configured = rule.Propagation;
        }

        return [declared, configured];
    }

    private static IEnumerable<string> FindRouteErrors(IEnumerable<Type> routes)
        => routes
            .Where(type => typeof(IDomainEvent).IsAssignableFrom(type))
            .Select(route => $"The outbox has a route for the domain event '{route.FullName}'. A domain event never leaves its "
                             + "bounded context: route the integration event of its mapper.");

    private static bool IsCheckMissing(DomainEventOptions options, IServiceProviderIsService registeredServices)
        => options is { AggregatesCollectEvents: true, RequireUndispatchedEventCheck: true }
           && !registeredServices.IsService(typeof(IDomainEventCheckMarker));
}
