namespace NEvo.Messaging.Outbox;

/// <summary>For an operator: an event that has not arrived, and why.</summary>
/// <param name="Behind">Later events that wait for this one.</param>
public sealed record UndeliveredEvent(Guid MessageId, string MessageType, string Receiver, string? Key, OutboxDeliveryStatus Status,
    int Attempts, int Deferrals, DateTime? NextAttemptAt, string? LastError, int Behind);
