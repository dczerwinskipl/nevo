using System.Data;
using System.Data.Common;
using LanguageExt;
using Microsoft.EntityFrameworkCore;
using NEvo.Core;
using NEvo.Transactions;
using NEvo.Transactions.Extensibility;

namespace NEvo.EntityFramework.Transactions;

/// <summary>
/// Thin adapter bridging NEvo.Transactions' <see cref="ITransactionProvider"/> to <see cref="IEfTransactionCoordinator"/>, the
/// only coordinator. EF-layer exceptions and completion states are mapped to their NEvo.Transactions counterparts.
/// Registered by <c>AddEntityFrameworkTransactions()</c>.
/// </summary>
public sealed class EfTransactionProvider : ITransactionProvider
{
    private readonly IEfTransactionCoordinator _coordinator;
    private readonly TransactionRetryOptions? _retryOptions;

    public EfTransactionProvider(IEfTransactionCoordinator coordinator)
        : this(coordinator, null)
    {
    }

    internal EfTransactionProvider(IEfTransactionCoordinator coordinator, TransactionRetryOptions? retryOptions)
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

    public Exception TranslateConflict(Exception exception) => EfTransactionExceptionMapper.TranslateConflict(Check.Null(exception));

    /// <summary>
    /// Retryable only for a confirmed rollback (<see cref="TransactionCompletionState.RolledBack"/>) of a transient failure:
    /// a transient <see cref="DbException"/> or <see cref="TimeoutException"/>, or a <see cref="DbUpdateConcurrencyException"/> or
    /// exactly a <see cref="ConcurrencyConflictException"/> when <see cref="TransactionRetryOptions.RetryOnConcurrencyConflict"/>
    /// is enabled. Cancellation, configuration, guarantee and uncertain-commit failures, and any other
    /// <see cref="InvalidOperationException"/> in the chain (business rules, duplicate processing, a type derived from the
    /// conflict) except an aborted transaction, are never retryable.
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
                    return false;
                case DbUpdateConcurrencyException:
                case ConcurrencyConflictException when current.GetType() == typeof(ConcurrencyConflictException):
                    return _retryOptions?.RetryOnConcurrencyConflict ?? false;
                case InvalidOperationException when current is not (TransactionAbortedException or EfTransactionAbortedException):
                    return false;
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
        private Exception? _reason;
        private Exception? _translatedReason;

        // Translated when read, and once: the reason of a checkpoint or of an ignored failure is recorded as EF Core threw it.
        public Exception? RollbackReason
        {
            get
            {
                if (!ReferenceEquals(transaction.RollbackReason, _reason))
                {
                    _reason = transaction.RollbackReason;
                    _translatedReason = _reason is null ? null : EfTransactionExceptionMapper.TranslateConflict(_reason);
                }

                return _translatedReason;
            }
        }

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
