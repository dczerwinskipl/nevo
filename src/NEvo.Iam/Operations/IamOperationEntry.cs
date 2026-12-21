using NEvo.EntityFramework.Transactions;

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

    /// <summary>The coordinator transaction the invocation's writes ran in (its own or an enclosing one it joined).</summary>
    public IEfTransaction? Transaction { get; private set; }

    public int AttributedChanges => Volatile.Read(ref _attributedChanges);

    public int OwnAuditRecords => Volatile.Read(ref _ownAuditRecords);

    public bool AuditWriteFailed => _auditWriteFailed;

    public bool IsFinalized => Result != IamEntryResult.Pending;

    public IamOperationContext ToContext() => new(OperationId, ParentOperationId, Operation);

    public void MarkInvoked(IEfTransaction? transaction)
    {
        Invoked = true;
        Transaction = transaction;
    }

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

/// <summary>An open execution scope: the entry whose invocation is running, bound to the IamDbContext of its DI scope.</summary>
internal sealed class IamExecutionScope
{
    private static readonly AsyncLocal<IamExecutionScope?> CurrentScope = new();

    private IamExecutionScope(IamOperationEntry entry, IamDbContext context, IamExecutionScope? parent)
    {
        Entry = entry;
        Context = context;
        Parent = parent;
    }

    public IamOperationEntry Entry { get; }

    public IamDbContext Context { get; }

    public IamExecutionScope? Parent { get; }

    /// <summary>Set when the scope was popped; a flow that captured it earlier skips it.</summary>
    public volatile bool Ended;

    /// <summary>The innermost open scope of the current flow.</summary>
    public static IamExecutionScope? Current
    {
        get
        {
            var scope = CurrentScope.Value;
            while (scope is { Ended: true })
                scope = scope.Parent;
            return scope;
        }
    }

    /// <summary>The innermost open scope bound to <paramref name="context"/>.</summary>
    public static IamExecutionScope? FindFor(IamDbContext context)
    {
        for (var scope = Current; scope is not null; scope = scope.Parent)
        {
            if (!scope.Ended && ReferenceEquals(scope.Context, context))
                return scope;
        }

        return null;
    }

    /// <summary>The open scope (any depth) whose entry has <paramref name="operationId"/>.</summary>
    public static IamExecutionScope? FindByOperation(Guid operationId)
    {
        for (var scope = Current; scope is not null; scope = scope.Parent)
        {
            if (!scope.Ended && scope.Entry.OperationId == operationId)
                return scope;
        }

        return null;
    }

    public static IamExecutionScope Push(IamOperationEntry entry, IamDbContext context)
    {
        var scope = new IamExecutionScope(entry, context, Current);
        CurrentScope.Value = scope;
        return scope;
    }

    public void Pop()
    {
        Ended = true;
        if (ReferenceEquals(CurrentScope.Value, this))
            CurrentScope.Value = Parent;
    }

    /// <summary>Hides every open scope in the calling flow (failure writer: no operation, no recursion).</summary>
    public static IDisposable Suppress()
    {
        var previous = CurrentScope.Value;
        CurrentScope.Value = null;
        return new Restore(() => CurrentScope.Value = previous);
    }

    private sealed class Restore(Action restore) : IDisposable
    {
        private int _done;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _done, 1) == 0)
                restore();
        }
    }
}

/// <summary>Attribution of one save in flight, applied to the scope's entry only when the save succeeds.</summary>
internal sealed record IamPendingSave(IamExecutionScope? Scope, int Changes, IReadOnlyList<(IamOperationEntry Entry, int Count)> OwnAudits, bool IncludesAudit);

internal static class EitherErrors
{
    public static Exception? LeftOrNull<T>(this Either<Exception, T> either) => either.MatchUnsafe(_ => null, error => error);
}
