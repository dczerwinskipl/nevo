namespace NEvo.Messaging.EntityFramework.Models;

public class OutboxMessage(Guid messageId, string payload, string messageType, string headers, string? partitionKey, int partition)
{
    public Guid MessageId { get; set; } = messageId;
    public string Payload { get; set; } = payload;
    public string MessageType { get; set; } = messageType;
    public string Headers { get; set; } = headers;
    public string? PartitionKey { get; set; } = partitionKey;
    public int Partition { get; set; } = partition;

    /// <summary>
    /// The order of publishing, stored in the column <c>Sequence</c>. Set when the object is created: it rises within a
    /// process and follows its UTC clock between processes.
    /// </summary>
    public long Order { get; set; } = NextOrder();

    public OutboxMessageStatus Status { get; set; } = OutboxMessageStatus.Created;

    /// <summary>Who the row is for; part of the primary key. Empty for an application that delivers by itself.</summary>
    public string Receiver { get; set; } = string.Empty;

    /// <summary>Counted delivery failures.</summary>
    public int Attempts { get; set; }

    /// <summary>Delivery failures that do not count.</summary>
    public int Deferrals { get; set; }

    public DateTime? NextAttemptAt { get; set; }
    public string? LastError { get; set; }

    /// <summary>Who has taken the row.</summary>
    public Guid? LeaseId { get; set; }

    /// <summary>Until when the row is taken, in UTC.</summary>
    public DateTime? LeasedUntil { get; set; }

    private static long _lastOrder;

    private static long NextOrder()
    {
        long last, next;
        do
        {
            last = Interlocked.Read(ref _lastOrder);
            next = Math.Max(last + 1, DateTime.UtcNow.Ticks);
        }
        while (Interlocked.CompareExchange(ref _lastOrder, next, last) != last);

        return next;
    }

    public enum OutboxMessageStatus
    {
        Created,
        Published,

        /// <summary>Set aside after failed deliveries.</summary>
        Failed,

        /// <summary>Given up by an operator.</summary>
        Discarded
    }
}

