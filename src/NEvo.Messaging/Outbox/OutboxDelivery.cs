using NEvo.Messaging.Transporting;

namespace NEvo.Messaging.Outbox;

/// <summary>One stored event on its way to one receiver, taken for a limited time.</summary>
public sealed record OutboxDelivery(MessageEnvelopeDto Message, string Receiver, int Attempts, int Deferrals, Guid LeaseId, DateTime LeasedUntil);
