using System.Data;
using System.Data.Common;
using LanguageExt;
using NEvo.Core;
using NEvo.EntityFramework.Transactions;
using NEvo.Messaging.EntityFramework.Transactions;
using NEvo.Messaging.Transactions;

namespace NEvo.Messaging.EntityFramework;

/// <summary>
/// Thin adapter bridging NEvo.Messaging's <see cref="ITransactionProvider"/> to NEvo.EntityFramework's
/// <see cref="IEfTransactionCoordinator"/>. EF-layer exceptions and completion states are mapped to their messaging counterparts.
/// </summary>
public sealed class EfMessagingTransactionProvider : ITransactionProvider
{
    private readonly IEfTransactionCoordinator _coordinator;
    private readonly TransactionRetryOptions? _retryOptions;

    public EfMessagingTransactionProvider(IEfTransactionCoordinator coordinator)
        : this(coordinator, null)
    {
    }

    internal EfMessagingTransactionProvider(IEfTransactionCoordinator coordinator, TransactionRetryOptions? retryOptions)
    {
        _coordinator = Check.Null(coordinator);
        _retryOptions = retryOptions;
    }

    public async Task<Either<Exception, TResult>> ExecuteInTransactionAsync<TResult>(
        TransactionOptions options,
        Func<ITransactionBoundary, CancellationToken, Task<Either<Exception, TResult>>> action,
        CancellationToken cancellationToken = default)
    {
        Check.Null(options);
        Check.Null(action);

        try
        {
            var result = await _coordinator.ExecuteInTransactionAsync(
                new EfTransactionOptions(options.IsolationLevel, options.StoreKey),
                (transaction, ct) => action(new EfTransactionBoundary(transaction), ct),
                cancellationToken);

            return result.MapLeft(EfTransactionExceptionMapper.Map);
        }
        catch (Exception ex)
        {
            return EfTransactionExceptionMapper.Map(ex);
        }
    }

    /// <summary>
    /// Retryable only for a confirmed rollback (<see cref="TransactionCompletionState.RolledBack"/>) of a transient failure:
    /// a transient <see cref="DbException"/> or <see cref="TimeoutException"/>, or a <see cref="DbUpdateConcurrencyException"/>
    /// when <see cref="TransactionRetryOptions.RetryOnConcurrencyConflict"/> is enabled. Cancellation, configuration,
    /// guarantee, duplicate-processing and uncertain-commit failures are never retryable.
    /// </summary>
    public bool IsTransientFailure(Exception exception, TransactionCompletionState completionState)
    {
        Check.Null(exception);
        if (completionState != TransactionCompletionState.RolledBack) return false;

        for (var current = exception; current is not null; current = current.InnerException)
        {
            switch (current)
            {
                case OperationCanceledException:
                case TransactionGuaranteeException:
                case TransactionConfigurationException:
                case TransactionCommitOutcomeUncertainException:
                case DuplicateMessageProcessingException:
                    return false;
                case DbUpdateConcurrencyException:
                    return _retryOptions?.RetryOnConcurrencyConflict ?? false;
            }
        }

        return _coordinator.IsTransientFailure(exception, EfTransactionExceptionMapper.Map(completionState));
    }

    private sealed class EfTransactionBoundary(IEfTransaction transaction) : ITransactionBoundary
    {
        public Guid TransactionId => transaction.TransactionId;
        public string? StoreKey => transaction.StoreKey;
        public IsolationLevel? IsolationLevel => transaction.IsolationLevel;
        public bool IsRollbackOnly => transaction.IsRollbackOnly;
        public Exception? RollbackReason => transaction.RollbackReason;
        public TransactionCompletionState State => EfTransactionExceptionMapper.Map(transaction.State);

        public void MarkRollbackOnly(Exception? reason = null) => transaction.MarkRollbackOnly(reason);

        public async Task<Either<Exception, Unit>> CheckpointAsync(CancellationToken cancellationToken = default)
        {
            try
            {
                return (await transaction.CheckpointAsync(cancellationToken)).MapLeft(EfTransactionExceptionMapper.Map);
            }
            catch (Exception ex)
            {
                transaction.MarkRollbackOnly(ex);
                return EfTransactionExceptionMapper.Map(ex);
            }
        }
    }
}
