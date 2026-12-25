using System.Data.Common;
using NEvo.Messaging.Outbox;
using NEvo.Messaging.Transactions;
using NEvo.Transactions;
using NEvo.Transactions.Extensibility;

namespace NEvo.Messaging.Web;

/// <summary>Which errors <c>/dispatch</c> answers as <c>unavailable</c>: the same message may be sent again.</summary>
internal static class TransientFailures
{
    /// <summary>
    /// Every single error must be transient. Errors are taken out of <see cref="AggregateException"/> and
    /// <see cref="IsolatedHandlerException"/> first.
    /// </summary>
    public static bool IsTransient(Exception error, ITransactionProvider? transactionProvider)
    {
        var errors = SingleErrors(error).ToArray();
        return errors.Length > 0 && errors.All(e => IsTransientSingle(e, transactionProvider));
    }

    private static IEnumerable<Exception> SingleErrors(Exception error) => error switch
    {
        AggregateException aggregate => aggregate.InnerExceptions.SelectMany(SingleErrors),
        IsolatedHandlerException { InnerException: { } cause } => SingleErrors(cause),
        _ => [error]
    };

    private static bool IsTransientSingle(Exception error, ITransactionProvider? transactionProvider)
    {
        var timedOut = false;
        for (var cause = error; cause is not null; cause = cause.InnerException)
        {
            switch (cause)
            {
                // Its causes, a cancellation or a connection error, do not change the answer.
                case MessageReceiverUnavailableException:
                    return true;
                case OperationCanceledException or TransactionCommitOutcomeUncertainException:
                    return false;
                case TimeoutException or DbException { IsTransient: true }:
                    timedOut = true;
                    break;
            }
        }

        // Processing has ended before the endpoint looks at the error.
        return timedOut || transactionProvider?.IsTransientFailure(error, TransactionCompletionState.RolledBack) == true;
    }
}
