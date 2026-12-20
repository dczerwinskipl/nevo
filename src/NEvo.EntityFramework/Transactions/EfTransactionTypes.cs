using System.Data;
using System.Data.Common;
using LanguageExt;
using Microsoft.EntityFrameworkCore;

namespace NEvo.EntityFramework.Transactions;

public enum EfTransactionCompletionState
{
    Active = 0,
    Committed = 1,
    RolledBack = 2,
    CommitOutcomeUncertain = 3
}

public sealed record EfTransactionOptions(
    IsolationLevel? IsolationLevel = null,
    string? StoreKey = null);

/// <summary>
/// Active EF Core local transaction handle exposed via <see cref="IEfTransactionCoordinator.CurrentTransaction"/>.
/// Commit, rollback, detachment, and disposal are lexically owned by
/// <see cref="IEfTransactionCoordinator.ExecuteInTransactionAsync{TResult}"/>.
/// </summary>
public interface IEfTransaction
{
    Guid TransactionId { get; }
    string? StoreKey { get; }
    IsolationLevel? IsolationLevel { get; }
    DbConnection Connection { get; }
    DbTransaction DbTransaction { get; }
    bool IsRollbackOnly { get; }
    Exception? RollbackReason { get; }
    EfTransactionCompletionState State { get; }

    void MarkRollbackOnly(Exception? reason = null);
    void Enlist(DbContext dbContext);
    Task<Either<Exception, Unit>> CheckpointAsync(CancellationToken cancellationToken = default);
}

public interface IEfConnectionScope : IAsyncDisposable
{
    DbConnection GetConnection(string? storeKey = null);
    bool HasSharedConnection(string? storeKey = null);
    ValueTask DiscardConnectionAsync(string? storeKey = null);
}

/// <summary>
/// Reusable scoped EF Core local transaction coordinator (messaging-independent).
/// </summary>
public interface IEfTransactionCoordinator
{
    IEfTransaction? CurrentTransaction { get; }
    bool HasActiveTransaction => CurrentTransaction is not null;

    Task<Either<Exception, TResult>> ExecuteInTransactionAsync<TResult>(
        EfTransactionOptions options,
        Func<IEfTransaction, CancellationToken, Task<Either<Exception, TResult>>> action,
        CancellationToken cancellationToken = default);

    Task<Either<Exception, Unit>> ExecuteInTransactionAsync(
        EfTransactionOptions options,
        Func<IEfTransaction, CancellationToken, Task<Either<Exception, Unit>>> action,
        CancellationToken cancellationToken = default);

    void EnlistDbContext(DbContext dbContext, string? storeKey = null);
    void EnsureEnlisted(DbContext dbContext, string? storeKey = null);
    bool IsTransientFailure(Exception exception, EfTransactionCompletionState completionState);
}

public class EfTransactionGuaranteeException(string message, Exception? innerException = null)
    : InvalidOperationException(message, innerException);

public class EfTransactionConfigurationException(string message, Exception? innerException = null)
    : InvalidOperationException(message, innerException);

public class EfTransactionAbortedException(Guid transactionId, string message, Exception? innerException = null)
    : InvalidOperationException(message, innerException)
{
    public Guid TransactionId { get; } = transactionId;
}

public class EfTransactionCommitOutcomeUncertainException(
    Guid transactionId,
    string message,
    Exception innerException,
    Exception? cleanupException = null)
    : Exception(message, innerException)
{
    public Guid TransactionId { get; } = transactionId;
    public Exception? CleanupException { get; } = cleanupException;
}
