namespace NEvo.Messaging.Outbox;

/// <summary>Why an event has not arrived yet.</summary>
public enum OutboxDeliveryStatus
{
    /// <summary>It will be taken again.</summary>
    Waiting,

    /// <summary>It waits for an operator.</summary>
    SetAside
}
