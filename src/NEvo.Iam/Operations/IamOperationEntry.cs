using NEvo.Transactions.Extensibility;

namespace NEvo.Iam.Operations;

internal enum IamEntryResult
{
    Pending,
    Right,
    Left,
    Duplicate
}

/// <summary>
/// The logical entry of one IAM operation, allocated before enforcement (handler stage 150 or <c>RunAsync</c>). Immutable once
/// finalized; the counters are updated by the guard while its execution scope is open.
/// </summary>
internal sealed class IamOperationEntry
{
    private int _open;
    private int _attributedChanges;
    private int _ownAuditRecords;
    private volatile bool _auditWriteFailed;

    public IamOperationEntry(
        string operation,
        Guid? parentOperationId,
        SubjectRef? actor,
        string? messageId,
        string? correlationId,
        string? causationId,
        string? applicationContext,
        DateTimeOffset startedAt)
    {
        Operation = operation;
        ParentOperationId = parentOperationId;
        Actor = actor;
        MessageId = messageId;
        CorrelationId = correlationId;
        CausationId = causationId;
        ApplicationContext = applicationContext;
        StartedAt = startedAt;
    }

    public Guid OperationId { get; } = Guid.NewGuid();

    /// <summary>
    /// Allocated by the callback of <c>IIamOperations.RunAsync</c>, in that call's own direct attempt (one per execution); a
    /// refused final attempt of the same call can be re-created from it. Never set on a refusal attached to a caller's scope.
    /// </summary>
    public bool IsRunAsyncCall { get; set; }

    /// <summary>
    /// A new, completed, never invoked entry with this entry's metadata: the final attempt of the same call failed before the
    /// callback ran (for example while opening its transaction).
    /// </summary>
    public IamOperationEntry Refused(Exception error, DateTimeOffset completedAt)
    {
        var refused = new IamOperationEntry(Operation, ParentOperationId, Actor, MessageId, CorrelationId, CausationId, ApplicationContext, StartedAt)
        {
            Affected = Affected
        };
        refused.Complete(error, duplicate: false, completedAt);
        return refused;
    }

    public string Operation { get; }

    public Guid? ParentOperationId { get; }

    public SubjectRef? Actor { get; }

    public string? Affected { get; set; }

    public string? MessageId { get; }

    public string? CorrelationId { get; }

    public string? CausationId { get; }

    public string? ApplicationContext { get; }

    public DateTimeOffset StartedAt { get; }

    public DateTimeOffset? CompletedAt { get; private set; }

    public IamEntryResult Result { get; private set; } = IamEntryResult.Pending;

    public Exception? Error { get; private set; }

    /// <summary>Set by the execution scope (stage 460 / <c>RunAsync</c>) for an actual invocation.</summary>
    public bool Invoked { get; private set; }

    /// <summary>The transaction the invocation's writes ran in (its own or an enclosing one it joined).</summary>
    public ITransactionBoundary? Transaction { get; private set; }

    /// <summary>The <see cref="IamDbContext"/> the open execution scope is bound to.</summary>
    public IamDbContext? Context { get; private set; }

    /// <summary>The execution scope is open: between the push and the pop of the invocation.</summary>
    public bool IsOpen => Volatile.Read(ref _open) == 1;

    public int AttributedChanges => Volatile.Read(ref _attributedChanges);

    public int OwnAuditRecords => Volatile.Read(ref _ownAuditRecords);

    public bool AuditWriteFailed => _auditWriteFailed;

    public bool IsFinalized => Result != IamEntryResult.Pending;

    public IamOperationContext ToContext(IServiceProvider services) => new(OperationId, ParentOperationId, Operation, services);

    public void MarkInvoked(ITransactionBoundary? transaction)
    {
        Invoked = true;
        Transaction = transaction;
    }

    public void Open(IamDbContext context)
    {
        Context = context;
        Volatile.Write(ref _open, 1);
    }

    public void Close() => Volatile.Write(ref _open, 0);

    public void AddAttributedChanges(int count) => Interlocked.Add(ref _attributedChanges, count);

    public void AddOwnAuditRecords(int count) => Interlocked.Add(ref _ownAuditRecords, count);

    public void MarkAuditWriteFailed() => _auditWriteFailed = true;

    public void Complete(Exception? error, bool duplicate, DateTimeOffset completedAt)
    {
        if (IsFinalized)
            return;

        Error = error;
        Result = duplicate ? IamEntryResult.Duplicate : error is null ? IamEntryResult.Right : IamEntryResult.Left;
        CompletedAt = completedAt;
    }
}

/// <summary>
/// The IAM entries attached to one foundation execution scope (<see cref="IExecutionScope.Items"/>). Thread-safe: parallel
/// flows of one scope attach concurrently.
/// </summary>
internal sealed class IamScopeEntries
{
    private readonly List<IamOperationEntry> _entries = [];

    public IReadOnlyList<IamOperationEntry> Snapshot()
    {
        lock (_entries) { return [.. _entries]; }
    }

    public void Add(IamOperationEntry entry)
    {
        lock (_entries) { _entries.Add(entry); }
    }
}

/// <summary>
/// Finds IAM entries through the foundation's execution scope tree (<see cref="IExecutionScopeAccessor"/>): an entry lives in
/// the <see cref="IExecutionScope.Items"/> of the scope that was current when it was allocated; the innermost open entry of
/// a flow is found by walking from the current scope to its parents.
/// </summary>
internal static class IamScopes
{
    /// <summary>Attaches <paramref name="entry"/> to the current execution scope; false when there is none.</summary>
    public static bool Attach(IExecutionScopeAccessor accessor, IamOperationEntry entry)
    {
        if (accessor.Current is not { } scope)
            return false;

        scope.Items.GetOrAdd(() => new IamScopeEntries()).Add(entry);
        return true;
    }

    /// <summary>The entries visible from the current scope, innermost scope first and newest entry first.</summary>
    public static IEnumerable<IamOperationEntry> Visible(IExecutionScopeAccessor? accessor)
    {
        for (var scope = accessor?.Current; scope is not null; scope = scope.Parent)
        {
            if (!scope.Items.TryGet<IamScopeEntries>(out var entries))
                continue;

            var snapshot = entries.Snapshot();
            for (var i = snapshot.Count - 1; i >= 0; i--)
                yield return snapshot[i];
        }
    }

    /// <summary>The innermost open execution scope of the current flow.</summary>
    public static IamOperationEntry? Innermost(IExecutionScopeAccessor? accessor) => Visible(accessor).FirstOrDefault(e => e.IsOpen);

    /// <summary>The innermost open execution scope bound to <paramref name="context"/>.</summary>
    public static IamOperationEntry? FindFor(IamDbContext context)
        => Visible(context.ScopeAccessor).FirstOrDefault(e => e.IsOpen && ReferenceEquals(e.Context, context));

    /// <summary>The open execution scope (any depth) whose entry has <paramref name="operationId"/>.</summary>
    public static IamOperationEntry? FindByOperation(IamDbContext context, Guid operationId)
        => Visible(context.ScopeAccessor).FirstOrDefault(e => e.IsOpen && e.OperationId == operationId);

    /// <summary>The newest entry of the flow that has not been invoked or finalized yet (stage 150 → stage 460 hand-over).</summary>
    public static IamOperationEntry? Pending(IExecutionScopeAccessor accessor)
        => Visible(accessor).FirstOrDefault(e => !e.Invoked && !e.IsFinalized);
}

/// <summary>Attribution of one save in flight, applied to the open entry only when the save succeeds.</summary>
internal sealed record IamPendingSave(IamOperationEntry? Entry, int Changes, IReadOnlyList<(IamOperationEntry Entry, int Count)> OwnAudits, bool IncludesAudit);

internal static class EitherErrors
{
    public static Exception? LeftOrNull<T>(this Either<Exception, T> either) => either.MatchUnsafe(_ => null, error => error);
}
