using NEvo.Audit.Extensibility;
using NEvo.Transactions.Extensibility;

namespace NEvo.Audit.Internal;

internal enum AuditEntryResult
{
    Pending,
    Right,
    Left,
    Duplicate
}

/// <summary>
/// The logical entry of one audited operation, allocated before enforcement (handler stage 150 or the start of
/// <c>ExecuteAsync</c>) and attached to the current execution scope. The counters are updated by the store adapter while its
/// execution scope is open.
/// </summary>
internal sealed class AuditOperationEntry : IExecutionScopeEntry
{
    private int _open;
    private int _attributedChanges;
    private int _ownRecords;
    private volatile bool _recordWriteFailed;

    public AuditOperationEntry(string operation, string storeKey, Guid? parentOperationId, AuditMetadata metadata)
    {
        Operation = operation;
        StoreKey = storeKey;
        ParentOperationId = parentOperationId;
        Metadata = metadata;
    }

    public Guid OperationId { get; } = Guid.NewGuid();

    public string Operation { get; }

    /// <summary>The normalized store key of the log this operation writes to.</summary>
    public string StoreKey { get; }

    public Guid? ParentOperationId { get; }

    public AuditMetadata Metadata { get; }

    public string? Target { get; set; }

    /// <summary>
    /// Allocated by the callback of <c>IAuditedExecutor</c> in that call's own direct attempt; a refused final attempt of the
    /// same call can be re-created from it. Never set on a refusal attached to a caller's scope.
    /// </summary>
    public bool IsExecutorCall { get; set; }

    public DateTimeOffset? CompletedAt { get; private set; }

    public AuditEntryResult Result { get; private set; } = AuditEntryResult.Pending;

    public Exception? Error { get; private set; }

    public bool Invoked { get; private set; }

    /// <summary>The transaction the invocation's writes ran in (its own or an enclosing one it joined).</summary>
    public ITransactionBoundary? Transaction { get; private set; }

    /// <summary>The DI scope the open execution scope runs in; its store adapter receives the records.</summary>
    public IServiceProvider? Services { get; private set; }

    public bool IsOpen => Volatile.Read(ref _open) == 1;

    public int AttributedChanges => Volatile.Read(ref _attributedChanges);

    public int OwnRecords => Volatile.Read(ref _ownRecords);

    public bool RecordWriteFailed => _recordWriteFailed;

    public bool IsFinalized => Result != AuditEntryResult.Pending;

    public AuditOperationInfo Info => new(OperationId, ParentOperationId, Operation, StoreKey);

    /// <summary>A new, completed, never invoked entry with this entry's metadata (the final attempt failed before its callback).</summary>
    public AuditOperationEntry Refused(Exception error, DateTimeOffset completedAt)
    {
        var refused = new AuditOperationEntry(Operation, StoreKey, ParentOperationId, Metadata) { Target = Target };
        refused.Complete(error, duplicate: false, completedAt);
        return refused;
    }

    public void MarkInvoked(ITransactionBoundary? transaction, IServiceProvider services)
    {
        Invoked = true;
        Transaction = transaction;
        Services = services;
    }

    public void Open() => Volatile.Write(ref _open, 1);

    public void Close() => Volatile.Write(ref _open, 0);

    public void AddAttributedChanges(int count) => Interlocked.Add(ref _attributedChanges, count);

    public void AddOwnRecords(int count) => Interlocked.Add(ref _ownRecords, count);

    public void MarkRecordWriteFailed() => _recordWriteFailed = true;

    public void Complete(Exception? error, bool duplicate, DateTimeOffset completedAt)
    {
        if (IsFinalized)
        {
            return;
        }

        Error = error;
        Result = duplicate ? AuditEntryResult.Duplicate : error is null ? AuditEntryResult.Right : AuditEntryResult.Left;
        CompletedAt = completedAt;
    }
}

internal static class EitherErrors
{
    public static Exception? LeftOrNull<T>(this Either<Exception, T> either) => either.MatchUnsafe(_ => null, error => error);
}
