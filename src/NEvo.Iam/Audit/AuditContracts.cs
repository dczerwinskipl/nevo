namespace NEvo.Iam;

/// <summary>Describes the security event. <see cref="OutcomeUnknown"/>: the commit outcome is uncertain.</summary>
public enum IamAuditOutcome
{
    Succeeded,
    Denied,
    Failed,
    OutcomeUnknown
}

/// <summary>
/// A success-path audit record. The writers add the <c>OperationId</c>, timestamp, correlation data and application context.
/// <paramref name="Details"/> never carries credential material; values under credential-like keys are redacted.
/// </summary>
public sealed record IamAuditRecord(
    string Operation,
    IamAuditOutcome Outcome,
    SubjectRef? Actor,
    string? Affected,
    string? ReasonCode,
    IReadOnlyDictionary<string, string>? Details);

/// <summary>
/// Success-path audit: stamps the current operation's <c>OperationId</c> and adds the record to the operation's
/// <see cref="IamDbContext"/>, so it commits atomically with the audited change. Throws
/// <see cref="IamTransactionRequiredException"/> without an open IAM operation and a coordinator transaction on
/// <see cref="IamPersistence.StoreKey"/>.
/// </summary>
public interface IIamAuditWriter
{
    void Record(IamAuditRecord record);
}

/// <summary>Immutable, finalized input of the failure writer, built by the boundary owner from the final outcome tree.</summary>
public sealed record IamFailureAuditEntry(
    Guid OperationId,
    Guid? ParentOperationId,
    string Operation,
    IamAuditOutcome Outcome,
    string ReasonCode,
    SubjectRef? Actor,
    string? Affected,
    string? MessageId,
    string? CorrelationId,
    string? CausationId,
    string? ApplicationContext,
    DateTimeOffset StartedAt,
    DateTimeOffset CompletedAt,
    IReadOnlyDictionary<string, string>? Details);

/// <summary>
/// Failure audit, called once per failed entry of the final outcome tree after the owning boundary completed. Runs in a new
/// DI scope with a fresh <see cref="IamDbContext"/> and its own audit-only coordinator transaction, bounded by
/// <see cref="IamOptions.FailureAuditTimeout"/>. For <see cref="IamAuditOutcome.OutcomeUnknown"/> it first looks for a success
/// record with the entry's <c>OperationId</c> and writes nothing when one exists. A write error is logged, counted
/// (<c>nevo.iam.audit.failure_write_errors</c>) and reported by the <c>nevo-iam-audit</c> health check.
/// </summary>
public interface IIamFailureAuditWriter
{
    Task<Either<Exception, Unit>> RecordAsync(IamFailureAuditEntry entry);
}
