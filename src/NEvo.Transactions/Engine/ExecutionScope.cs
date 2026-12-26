using NEvo.Transactions.Extensibility;

namespace NEvo.Transactions.Engine;

/// <summary>The transaction visible in a scope, with the DI scope that owns it.</summary>
internal sealed record TransactionHolder(ITransactionBoundary Boundary, IServiceProvider? Services, object? ScopeToken);

/// <summary>Scoped identity of a DI scope; compares the owner scope of a transaction with a caller's scope.</summary>
internal sealed class ExecutionServiceScopeToken;

/// <summary>A node of the execution scope tree. Only the engine creates and completes scopes.</summary>
internal sealed class ExecutionScope : IExecutionScope
{
    private readonly object _gate = new();
    private readonly List<ExecutionScope> _children = [];
    private readonly List<object>? _events;
    private volatile TransactionHolder? _holder;
    private Either<Exception, Unit> _result = Unit.Default;

    internal ExecutionScope(
        ExecutionScopeKind kind,
        string? name,
        ExecutionScope? parent,
        bool isolated,
        int attemptNumber,
        IServiceProvider? services)
    {
        Kind = kind;
        Name = name;
        Parent = parent;
        IsIsolated = isolated;
        AttemptNumber = attemptNumber;
        Services = services;
        Root = parent?.Root ?? this;
        if (parent is null)
        {
            _events = [];
        }
        else
        {
            parent.AddChild(this);
        }
    }

    public Guid ScopeId { get; } = Guid.NewGuid();
    public string? Name { get; }
    public ExecutionScopeKind Kind { get; }
    public ExecutionScope? Parent { get; }
    public ExecutionScope Root { get; }
    public bool IsIsolated { get; }
    public ITransactionBoundary? OwnedTransaction { get; private set; }
    public ITransactionBoundary? JoinedTransaction { get; private set; }
    public ITransactionBoundary? BoundaryTransaction { get; private set; }
    public ITransactionBoundary? ActiveTransaction => FindVisible()?.Boundary;
    public int AttemptNumber { get; }
    public ExecutionItems Items { get; } = new();

    IExecutionScope? IExecutionScope.Parent => Parent;
    IExecutionScope IExecutionScope.Root => Root;

    /// <summary>The DI scope this execution scope runs in.</summary>
    internal IServiceProvider? Services { get; }

    internal Either<Exception, Unit> Result => _result;

    /// <summary>Final state of the owned (Operation) or boundary (Attempt) transaction.</summary>
    internal TransactionCompletionState? TransactionState { get; private set; }

    internal Guid? TransactionId => (Kind == ExecutionScopeKind.Attempt ? BoundaryTransaction : OwnedTransaction)?.TransactionId;

    /// <summary>The nearest live transaction, stopping at an isolation boundary.</summary>
    internal TransactionHolder? FindVisible()
    {
        for (var scope = this; scope is not null; scope = scope.Parent)
        {
            if (scope._holder is { } holder)
            {
                return holder;
            }

            if (scope.IsIsolated)
            {
                return null;
            }
        }

        return null;
    }

    internal void AttachOwned(ITransactionBoundary boundary, IServiceProvider services)
    {
        if (Kind == ExecutionScopeKind.Attempt)
        {
            BoundaryTransaction = boundary;
            if (Parent is { Kind: ExecutionScopeKind.Operation } operation)
            {
                operation.OwnedTransaction = boundary;
            }
        }
        else
        {
            OwnedTransaction = boundary;
            if (Parent is { Kind: ExecutionScopeKind.Attempt, BoundaryTransaction: null } attempt)
            {
                attempt.BoundaryTransaction = boundary;
            }
        }

        _holder = new TransactionHolder(boundary, services, TransactionEngine.TokenOf(services));
    }

    internal void AttachJoined(TransactionHolder holder)
    {
        JoinedTransaction = holder.Boundary;
        _holder = holder;
    }

    internal void Detach() => _holder = null;

    internal void RecordTransactionState(ITransactionBoundary boundary, TransactionCompletionState state)
    {
        TransactionState = state;
        if (Kind == ExecutionScopeKind.Attempt && Parent is { } operation && ReferenceEquals(operation.OwnedTransaction, boundary))
        {
            operation.TransactionState = state;
        }
        else if (Kind == ExecutionScopeKind.Operation && Parent is { Kind: ExecutionScopeKind.Attempt } attempt
                 && ReferenceEquals(attempt.BoundaryTransaction, boundary))
        {
            attempt.TransactionState = state;
        }
    }

    internal void Complete(Either<Exception, Unit> result) => _result = result;

    internal void Enqueue(object lifecycleEvent)
    {
        var root = Root;
        lock (root._gate)
        {
            root._events!.Add(lifecycleEvent);
        }
    }

    internal object[] DrainEvents()
    {
        lock (_gate)
        {
            var events = _events!.ToArray();
            _events.Clear();
            return events;
        }
    }

    internal ExecutionScope[] Children
    {
        get
        {
            lock (_gate)
            {
                return [.. _children];
            }
        }
    }

    private void AddChild(ExecutionScope child)
    {
        lock (_gate)
        {
            _children.Add(child);
        }
    }

    public override string ToString() => $"{Kind} '{Name}' ({ScopeId})";
}
