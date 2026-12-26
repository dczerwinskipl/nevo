using System.Data;

namespace NEvo.Transactions.Extensibility;

/// <summary>
/// Active local transaction handle exposed to nested work.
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

/// <summary>Provider-neutral local transaction mechanics (for example <c>EfTransactionProvider</c> in NEvo.EntityFramework).</summary>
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

    /// <summary>
    /// Returns a <see cref="ConcurrencyConflictException"/> for the conflict exception of the store, with the original as its inner
    /// exception, and any other exception unchanged. Called when an error leaves a message handler.
    /// </summary>
    Exception TranslateConflict(Exception exception) => exception;
}

/// <summary>
/// View of the ambient transaction of the current execution (injectable, and <c>context.GetTransactionContext()</c> in
/// Messaging). It shows a transaction only when it belongs to the DI scope the view was taken from.
/// </summary>
public interface ITransactionContext
{
    ITransactionBoundary? CurrentTransaction { get; }
    bool IsActive => CurrentTransaction is not null;
    bool IsRollbackOnly => CurrentTransaction?.IsRollbackOnly ?? false;
    void MarkRollbackOnly(Exception? reason = null);
}

/// <summary>Provider input for one transaction.</summary>
public sealed record TransactionOptions(
    IsolationLevel? IsolationLevel = null,
    string? StoreKey = null,
    TransactionRetryMode RetryMode = TransactionRetryMode.Default);
