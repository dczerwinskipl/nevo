using System.Data.Common;
using NEvo.Messaging.Outbox;
using NEvo.Messaging.Transactions;
using NEvo.Transactions;

namespace NEvo.Messaging.Web;

/// <summary>Which errors <c>/dispatch</c> answers as <c>unavailable</c>: the same message may be sent again.</summary>
internal static class TransientFailures
{
    /// <summary>
    /// Every single error must be transient. Errors are taken out of every <see cref="AggregateException"/>, also one that is the
    /// cause of another error, and out of <see cref="IsolatedHandlerException"/>.
    /// </summary>
    /// <param name="error">The failure of the dispatched message.</param>
    /// <param name="knownToProvider">Whether the transaction provider calls a single error transient.</param>
    public static bool IsTransient(Exception error, Func<Exception, bool> knownToProvider)
    {
        if (error is IsolatedHandlerException { InnerException: { } isolated })
        {
            return IsTransient(isolated, knownToProvider);
        }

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
                // InnerException is only its first error. A provider reads the causes that way too, so it is not asked about
                // the error around the aggregate.
                case AggregateException aggregate:
                    return aggregate.InnerExceptions.Count > 0
                        && aggregate.InnerExceptions.All(e => IsTransient(e, knownToProvider));
                case TimeoutException or DbException { IsTransient: true }:
                    timedOut = true;
                    break;
            }
        }

        return timedOut || knownToProvider(error);
    }
}
