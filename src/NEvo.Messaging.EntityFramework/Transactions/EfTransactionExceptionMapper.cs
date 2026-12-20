using NEvo.EntityFramework.Transactions;
using NEvo.Messaging.Transactions;

namespace NEvo.Messaging.EntityFramework.Transactions;

/// <summary>Maps the EF-layer transaction exceptions and states of NEvo.EntityFramework to their NEvo.Messaging counterparts.</summary>
internal static class EfTransactionExceptionMapper
{
    public static Exception Map(Exception exception) => exception switch
    {
        EfTransactionGuaranteeException ex => new TransactionGuaranteeException(ex.Message, ex),
        EfTransactionConfigurationException ex => new TransactionConfigurationException(ex.Message, ex),
        EfTransactionAbortedException ex => new TransactionAbortedException(ex.TransactionId, ex.Message, ex.InnerException),
        EfTransactionCommitOutcomeUncertainException ex => new TransactionCommitOutcomeUncertainException(
            ex.TransactionId, ex.Message, ex.InnerException ?? ex, ex.CleanupException is null ? null : Map(ex.CleanupException)),
        AggregateException ex => MapAggregate(ex),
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
    private static Exception MapAggregate(AggregateException exception)
    {
        var inner = exception.InnerExceptions;
        var mapped = inner.Select(Map).ToArray();
        return mapped.Where((ex, i) => !ReferenceEquals(ex, inner[i])).Any()
            ? new AggregateException(exception.Message, mapped)
            : exception;
    }
}
