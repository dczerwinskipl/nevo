using System.Runtime.CompilerServices;
using NEvo.Audit.Extensibility;

namespace NEvo.Audit.EntityFramework;

/// <summary>Write path of an audit row; reconciliation of an uncertain commit uses it (never the outcome).</summary>
public enum AuditRecordSource
{
    /// <summary>Written inside the operation's transaction, any outcome.</summary>
    Operation,

    /// <summary>Written by the failure writer after the root's final outcome.</summary>
    FinalOutcome
}

/// <summary>Read model of the append-only audit table; created only by NEvo.Audit (private constructor and setters).</summary>
public sealed class AuditRecord
{
    private static readonly ConditionalWeakTable<AuditRecord, object> Created = new();

    private AuditRecord()
    {
    }

    public Guid Id { get; private set; }

    public Guid OperationId { get; private set; }

    public Guid? ParentOperationId { get; private set; }

    public string Operation { get; private set; } = default!;

    public string Action { get; private set; } = default!;

    public AuditOutcome Outcome { get; private set; }

    public AuditRecordSource Source { get; private set; }

    public string? ActorKind { get; private set; }

    public string? ActorId { get; private set; }

    public string? Target { get; private set; }

    public string? ReasonCode { get; private set; }

    /// <summary>Redacted details, a JSON object.</summary>
    public string? Details { get; private set; }

    public string? MessageId { get; private set; }

    public string? CorrelationId { get; private set; }

    public string? CausationId { get; private set; }

    public string? ApplicationContext { get; private set; }

    public DateTimeOffset StartedAt { get; private set; }

    public DateTimeOffset RecordedAt { get; private set; }

    /// <summary>True for an instance NEvo.Audit created (the append-only rule rejects any other added record).</summary>
    internal static bool IsGenuine(AuditRecord record) => Created.TryGetValue(record, out _);

    internal static AuditRecord Create(
        AuditOperationInfo operation, string action, AuditOutcome outcome, AuditRecordSource source, string? target, string? reasonCode,
        string? actorKind, string? actorId, IReadOnlyDictionary<string, string>? details, AuditMetadata metadata, DateTimeOffset recordedAt)
    {
        var record = new AuditRecord
        {
            Id = Guid.NewGuid(),
            OperationId = operation.OperationId,
            ParentOperationId = operation.ParentOperationId,
            Operation = operation.Operation,
            Action = action,
            Outcome = outcome,
            Source = source,
            ActorKind = actorKind,
            ActorId = actorId,
            Target = target,
            ReasonCode = reasonCode,
            Details = AuditRedaction.Serialize(details),
            MessageId = metadata.MessageId,
            CorrelationId = metadata.CorrelationId,
            CausationId = metadata.CausationId,
            ApplicationContext = metadata.ApplicationContext,
            StartedAt = metadata.StartedAt,
            RecordedAt = recordedAt
        };
        Created.Add(record, new object());
        return record;
    }
}
