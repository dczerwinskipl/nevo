using Microsoft.EntityFrameworkCore;
using NEvo.Transactions;
using NEvo.Transactions.Extensibility;

namespace NEvo.EntityFramework.Transactions;

/// <summary>Maps the EF-layer transaction exceptions and states of NEvo.EntityFramework to their NEvo.Transactions counterparts.</summary>
internal static class EfTransactionExceptionMapper
{
    public static Exception Map(Exception exception) => exception switch
    {
        EfTransactionGuaranteeException ex => new TransactionGuaranteeException(ex.Message, ex),
        EfTransactionConfigurationException ex => new TransactionConfigurationException(ex.Message, ex),
        EfTransactionAbortedException ex => new TransactionAbortedException(
            ex.TransactionId, ex.Message, ex.InnerException is null ? null : TranslateConflict(ex.InnerException)),
        EfTransactionCommitOutcomeUncertainException ex => new TransactionCommitOutcomeUncertainException(
            ex.TransactionId, ex.Message, ex.InnerException ?? ex, ex.CleanupException is null ? null : Map(ex.CleanupException)),
        DbUpdateConcurrencyException ex => TranslateConflict(ex),
        AggregateException ex => MapAggregate(ex, Map),
        _ => exception
    };

    /// <summary>
    /// The general conflict for a <see cref="DbUpdateConcurrencyException"/> that is the error itself or stands inside an
    /// <see cref="AggregateException"/>; every other exception unchanged. It does not look below any other exception.
    /// </summary>
    public static Exception TranslateConflict(Exception exception) => exception switch
    {
        DbUpdateConcurrencyException ex => new ConcurrencyConflictException(innerException: ex),
        AggregateException ex => MapAggregate(ex, TranslateConflict),
        _ => exception
    };

    public static TransactionCompletionState Map(EfTransactionCompletionState state) => state switch
    {
        EfTransactionCompletionState.Active => TransactionCompletionState.Active,
        EfTransactionCompletionState.Committed => TransactionCompletionState.Committed,
        EfTransactionCompletionState.RolledBack => TransactionCompletionState.RolledBack,
        EfTransactionCompletionState.CommitOutcomeUncertain => TransactionCompletionState.CommitOutcomeUncertain,
        _ => throw new ArgumentOutOfRangeException(nameof(state), state, null)
    };

    public static EfTransactionCompletionState Map(TransactionCompletionState state) => state switch
    {
        TransactionCompletionState.Active => EfTransactionCompletionState.Active,
        TransactionCompletionState.Committed => EfTransactionCompletionState.Committed,
        TransactionCompletionState.RolledBack => EfTransactionCompletionState.RolledBack,
        TransactionCompletionState.CommitOutcomeUncertain => EfTransactionCompletionState.CommitOutcomeUncertain,
        _ => throw new ArgumentOutOfRangeException(nameof(state), state, null)
    };

    // Keeps the aggregate (and its inner instances) untouched unless an inner exception needs mapping,
    // so callers that inspect aggregated handler failures still see the original instances.
    private static Exception MapAggregate(AggregateException exception, Func<Exception, Exception> map)
    {
        var inner = exception.InnerExceptions;
        var mapped = inner.Select(map).ToArray();
        return mapped.Where((ex, i) => !ReferenceEquals(ex, inner[i])).Any()
            ? new AggregateException(exception.Message, mapped)
            : exception;
    }
}
