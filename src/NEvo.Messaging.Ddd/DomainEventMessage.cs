using NEvo.Ddd;
using NEvo.Messaging.Events;

namespace NEvo.Messaging.Ddd;

/// <summary>Carries a plain domain event through the message pipeline. It never leaves this package.</summary>
internal sealed record DomainEventMessage<TEvent>(TEvent DomainEvent) : Event, IInProcessMessage where TEvent : IDomainEvent
{
    object IInProcessMessage.Content => DomainEvent;
}
