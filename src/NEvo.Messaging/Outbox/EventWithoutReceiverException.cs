namespace NEvo.Messaging.Outbox;

/// <summary>With the outbox delivery registered, a published event has neither a handler in this host nor a receiver.</summary>
public class EventWithoutReceiverException(Type eventType)
    : InvalidOperationException(
        $"Event '{eventType.FullName}' has no handler in this host and no receiver. Route it with "
        + $"{nameof(OutboxDeliveryOptions)}.{nameof(OutboxDeliveryOptions.Route)} or register a handler.");
