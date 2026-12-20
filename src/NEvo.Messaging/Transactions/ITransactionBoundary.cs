using System.Data;

namespace NEvo.Messaging.Transactions;

/// <summary>
/// Active local transaction handle exposed to nested middleware and handlers.
/// Commit, rollback, and disposal are lexically owned by <see cref="ITransactionProvider.ExecuteInTransactionAsync{TResult}"/>.
/// </summary>
public interface ITransactionBoundary
{
    Guid TransactionId { get; }
    string? StoreKey { get; }
    IsolationLevel? IsolationLevel { get; }
    bool IsRollbackOnly { get; }
    Exception? RollbackReason { get; }
    TransactionCompletionState State { get; }

    void MarkRollbackOnly(Exception? reason = null);
    Task<Either<Exception, Unit>> CheckpointAsync(CancellationToken cancellationToken = default);
}

public interface ITransactionProvider
{
    /// <summary>
    /// Lexically owns the local transaction lifecycle: opens it, runs <paramref name="action"/>, checkpoints and commits on
    /// <c>Right &amp;&amp; !IsRollbackOnly</c>, otherwise rolls back (with <see cref="CancellationToken.None"/>), and disposes everything.
    /// </summary>
    Task<Either<Exception, TResult>> ExecuteInTransactionAsync<TResult>(
        TransactionOptions options,
        Func<ITransactionBoundary, CancellationToken, Task<Either<Exception, TResult>>> action,
        CancellationToken cancellationToken = default);

    bool IsTransientFailure(Exception exception, TransactionCompletionState completionState);
}

public interface ITransactionContext
{
    ITransactionBoundary? CurrentTransaction { get; }
    bool IsActive => CurrentTransaction is not null;
    bool IsRollbackOnly => CurrentTransaction?.IsRollbackOnly ?? false;
    void MarkRollbackOnly(Exception? reason = null);
}
