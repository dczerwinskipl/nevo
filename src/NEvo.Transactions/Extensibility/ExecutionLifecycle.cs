using NEvo.Core;

namespace NEvo.Transactions.Extensibility;

/// <summary>
/// Library extension point notified by the transaction engine. Register it in DI (AddSingleton / TryAddEnumerable).
/// Observers are invoked sequentially after the root's transactions have finished, with <see cref="CancellationToken.None"/>;
/// their exceptions are logged and never change results.
/// </summary>
public interface IExecutionLifecycleObserver
{
    /// <summary>Once per owned transaction, after the provider returned.</summary>
    ValueTask OnTransactionCompletedAsync(TransactionCompleted completed, CancellationToken cancellationToken) => default;

    /// <summary>Once per attempt of an owned transaction.</summary>
    ValueTask OnAttemptCompletedAsync(AttemptCompleted completed, CancellationToken cancellationToken) => default;

    /// <summary>Exactly once per root, after all retries and every transaction under it completed.</summary>
    ValueTask OnOperationCompletedAsync(OperationCompleted completed, CancellationToken cancellationToken) => default;
}

public sealed record TransactionCompleted(IExecutionScope Scope, Guid TransactionId, string? StoreKey, TransactionCompletionState State, Exception? Error);

public sealed record AttemptCompleted(IExecutionScope Attempt, Either<Exception, Unit> Result, TransactionCompletionState? BoundaryTransactionState, bool WillRetry);

public sealed record OperationCompleted(IExecutionScope Root, Either<Exception, Unit> Result, ExecutionOutcomeTree Tree);

/// <summary>Immutable snapshot of a root's execution scope tree, taken after the root completed.</summary>
public sealed class ExecutionOutcomeTree
{
    private readonly Dictionary<Guid, ExecutionScopeOutcome> _byScope;

    internal ExecutionOutcomeTree(IReadOnlyList<ExecutionScopeOutcome> scopes)
    {
        Scopes = scopes;
        _byScope = scopes.ToDictionary(o => o.Scope.ScopeId);
    }

    /// <summary>Every scope of the root, pre-order.</summary>
    public IReadOnlyList<ExecutionScopeOutcome> Scopes { get; }

    /// <summary>
    /// True when work that ran in <paramref name="scope"/> was re-executed by a later attempt: the scope lies at or beneath a
    /// replaced attempt (<see cref="ExecutionScopeOutcome.IsReplacedAttempt"/>) and the work ran in no transaction
    /// (<paramref name="transactionId"/> is null) or in the boundary transaction of a replaced attempt on its ancestor path.
    /// Work of an independently finalized transaction (RequiresNew, isolated boundaries) is never replaced work.
    /// </summary>
    public bool IsReplacedWork(IExecutionScope scope, Guid? transactionId)
    {
        Check.Null(scope);
        var replacedAny = false;
        for (var current = scope; current is not null; current = current.Parent)
        {
            if (!_byScope.TryGetValue(current.ScopeId, out var outcome) || !outcome.IsReplacedAttempt)
            {
                continue;
            }

            replacedAny = true;
            if (transactionId is { } id && current.BoundaryTransaction?.TransactionId == id)
            {
                return true;
            }
        }

        return replacedAny && transactionId is null;
    }
}

/// <param name="Scope">The scope.</param>
/// <param name="Result">Its result.</param>
/// <param name="TransactionId">Operation: the owned transaction; Attempt: the boundary transaction.</param>
/// <param name="TransactionState">The final state of that transaction.</param>
/// <param name="IsSuperseded">An attempt followed by a later attempt of the same Operation, or a scope beneath one.</param>
/// <param name="IsReplacedAttempt">An attempt followed by a later attempt of the same Operation: this node itself, not inherited.</param>
public sealed record ExecutionScopeOutcome(
    IExecutionScope Scope,
    Either<Exception, Unit> Result,
    Guid? TransactionId,
    TransactionCompletionState? TransactionState,
    bool IsSuperseded,
    bool IsReplacedAttempt = false);
