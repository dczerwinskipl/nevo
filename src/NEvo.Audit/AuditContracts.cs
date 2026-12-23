using NEvo.Authorization;
using NEvo.Transactions;

namespace NEvo.Audit;

/// <summary>The outcome an audit record describes. <c>Failed</c> and <c>OutcomeUnknown</c> are reserved for the failure path.</summary>
public enum AuditOutcome
{
    Succeeded,
    Denied,
    Failed,
    OutcomeUnknown
}

/// <summary>
/// An event of the current audited operation; committed or rolled back with the operation's changes. <see cref="Details"/> never
/// carries credential material: values under sensitive keys are stored as <see cref="AuditRedaction.Redacted"/>.
/// </summary>
public sealed record AuditEvent(string Action, string? Target = null, IReadOnlyDictionary<string, string>? Details = null)
{
    /// <summary><c>Succeeded</c> or <c>Denied</c>; <c>Failed</c> and <c>OutcomeUnknown</c> throw <see cref="ArgumentException"/> in <see cref="IAuditLog.Record"/>.</summary>
    public AuditOutcome Outcome { get; init; } = AuditOutcome.Succeeded;

    /// <summary>Default: the operation's captured actor.</summary>
    public Principal? Actor { get; init; }

    public string? ReasonCode { get; init; }
}

/// <summary>Identity of an audited operation.</summary>
public sealed record AuditOperationInfo(Guid OperationId, Guid? ParentOperationId, string Operation, string StoreKey);

/// <summary>The audit log of the current flow (scoped).</summary>
public interface IAuditLog
{
    /// <summary>The innermost open audited operation of this flow.</summary>
    Option<AuditOperationInfo> Current { get; }

    /// <summary>
    /// Adds the event to the operation's transaction; it commits or rolls back with the operation.
    /// </summary>
    /// <exception cref="AuditOperationRequiredException">No open operation, or no active transaction on its store.</exception>
    /// <exception cref="ArgumentException">A <c>Failed</c> or <c>OutcomeUnknown</c> outcome.</exception>
    void Record(AuditEvent auditEvent);
}

/// <summary>Marks a handler as an audited operation. The operation name is <paramref name="operation"/>, otherwise the message type name.</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, Inherited = false)]
public sealed class AuditedAttribute(string? operation = null) : Attribute
{
    public string? Operation { get; } = operation;
}

/// <summary>
/// Same overloads, defaults and closure rules as <see cref="ITransactionalExecutor"/> (DEC-21), plus the operation name.
/// Propagation must be <c>Required</c> or <c>RequiresNew</c> (<c>Supports</c> and <c>Suppress</c> throw
/// <see cref="ArgumentException"/>); the effective store selects the log. Default policy: <c>Required</c> on the default store.
/// </summary>
public interface IAuditedExecutor
{
    Task<Either<Exception, T>> ExecuteAsync<T>(string operation,
        Func<CancellationToken, Task<Either<Exception, T>>> work, CancellationToken cancellationToken = default);

    Task<Either<Exception, T>> ExecuteAsync<T>(string operation, TransactionPolicy policy,
        Func<CancellationToken, Task<Either<Exception, T>>> work, CancellationToken cancellationToken = default);

    Task<Either<Exception, T>> ExecuteAsync<TService, T>(string operation,
        Func<TService, CancellationToken, Task<Either<Exception, T>>> work, CancellationToken cancellationToken = default)
        where TService : notnull;

    Task<Either<Exception, T>> ExecuteAsync<TService, T>(string operation, TransactionPolicy policy,
        Func<TService, CancellationToken, Task<Either<Exception, T>>> work, CancellationToken cancellationToken = default)
        where TService : notnull;
}

/// <summary>Implemented by exceptions that know their audit reason code (for example NEvo.Iam's guard exceptions).</summary>
public interface IAuditReasonCode
{
    string AuditReasonCode { get; }
}

/// <summary>
/// Implemented by exceptions that supply explicit, audit-safe details for the failure record of their operation (opt-in, like
/// <see cref="IAuditReasonCode"/>). The first implementation in the error chain wins, searched in the same order as
/// <see cref="IAuditReasonCode"/>. Its entries are added to the record's details next to the framework's own keys, which they never
/// replace (<c>error</c>), and are redacted by key like every other detail (<see cref="AuditRedaction"/>). Exception messages,
/// <see cref="Exception.Data"/> and other properties are never read: supply only values that are safe to persist.
/// </summary>
public interface IAuditFailureDetails
{
    IReadOnlyDictionary<string, string> AuditFailureDetails { get; }
}

/// <summary>A change or an explicit event needs an open audited operation with an active transaction on its store.</summary>
public sealed class AuditOperationRequiredException(string message) : InvalidOperationException(message), IAuditReasonCode
{
    public string AuditReasonCode => "operation-required";
}

/// <summary>The operation changed tracked state but wrote no record carrying its own operation id.</summary>
public sealed class AuditRecordMissingException(string operation)
    : Exception($"Audited operation '{operation}' changed state but wrote no audit record.", null), IAuditReasonCode
{
    public string Operation { get; } = operation;

    public string AuditReasonCode => "audit-missing";
}

/// <summary>Audit is not configured as the operation needs (no log for the store, no execution scope, no transaction), or a store rule was broken.</summary>
public sealed class AuditConfigurationException(string message) : InvalidOperationException(message);
