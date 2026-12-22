using NEvo.Authorization;

namespace NEvo.Audit.Extensibility;

/// <summary>
/// A store adapter (scoped): adds records to the operation's transaction and writes failure records in a fresh scope.
/// </summary>
public interface IAuditStore
{
    /// <summary>The transactional store key this log is bound to (null or empty: the default store).</summary>
    string StoreKey { get; }

    /// <summary>
    /// Adds the event to the transaction of the current DI scope (nothing is written yet). The event's details are already
    /// redacted; <see cref="AuditEvent.Actor"/> falls back to <see cref="AuditMetadata.Actor"/>.
    /// </summary>
    void Append(AuditOperationInfo operation, AuditEvent auditEvent, AuditMetadata metadata);

    /// <summary>
    /// Writes one failure record. Called on an instance resolved from a <b>fresh DI scope</b> with no execution scope current,
    /// bounded by <see cref="AuditOptions.FailureWriteTimeout"/>. The adapter writes in its own audit-only transaction
    /// (RequiresNew, retry disabled, this store) and, for <see cref="AuditOutcome.OutcomeUnknown"/>, first looks for any record
    /// with the same operation id written by the operation itself, in which case nothing is written.
    /// </summary>
    Task<Either<Exception, Unit>> WriteFailureAsync(AuditFailure failure, CancellationToken cancellationToken);

    /// <summary>Completeness: an operation that changed state in this store must have written a record of its own.</summary>
    bool RequireRecords => true;

    /// <summary>
    /// Called before each flush of an audited operation: puts back every record this store appended that is not persisted yet and
    /// is no longer pending (for example the application cleared the change tracker after the save that produced an automatic
    /// event). Default: nothing to do.
    /// </summary>
    void AttachPendingRecords()
    {
    }

    /// <summary>The records appended through this store that are still not persisted; a non-zero value after the final flush fails the operation.</summary>
    int PendingRecords => 0;
}

/// <summary>Registers the log of one store: the adapter's singleton view used for validation and routing.</summary>
public sealed record AuditStoreRegistration(string StoreKey, bool RequireRecords = true);

public sealed record AuditMetadata(
    Principal? Actor,
    string? MessageId,
    string? CorrelationId,
    string? CausationId,
    string? ApplicationContext,
    DateTimeOffset StartedAt);

public sealed record AuditFailure(
    Guid OperationId,
    Guid? ParentOperationId,
    string Operation,
    AuditOutcome Outcome,
    string ReasonCode,
    string? Target,
    AuditMetadata Metadata,
    DateTimeOffset CompletedAt,
    IReadOnlyDictionary<string, string>? Details);

/// <summary>Adds integration metadata (Messaging: message, correlation and causation ids). Resolved from the operation's DI scope.</summary>
public interface IAuditMetadataEnricher
{
    void Enrich(AuditMetadataBuilder metadata);
}

public sealed class AuditMetadataBuilder
{
    public string? MessageId { get; set; }

    public string? CorrelationId { get; set; }

    public string? CausationId { get; set; }
}

/// <summary>Change attribution reported by adapters (singleton).</summary>
public interface IAuditChangeSink
{
    /// <summary>Counts changes toward the innermost open operation of <paramref name="storeKey"/>; false when none is open.</summary>
    bool Attribute(string storeKey, int changes);

    void MarkRecordWriteFailed(string storeKey);

    /// <summary>
    /// Adds an automatic event (for example a change event) to the innermost open operation of <paramref name="storeKey"/>, as if
    /// it had been recorded with <see cref="IAuditLog.Record"/>; false when none is open.
    /// </summary>
    bool Record(string storeKey, AuditEvent auditEvent);

    /// <summary>The innermost open operation of the store, or none.</summary>
    Option<AuditOperationInfo> Innermost(string storeKey);
}
