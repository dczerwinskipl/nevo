namespace NEvo.Transactions;

/// <summary>Somebody else changed the same data first. NEvo.Messaging.Web answers it with 409.</summary>
public class ConcurrencyConflictException(string? message = null, Exception? innerException = null)
    : InvalidOperationException(message ?? "The data was changed meanwhile. Look again and repeat.", innerException)
{
    /// <summary>The code of every conflict in an HTTP answer. A derived type cannot change it.</summary>
    public const string Code = "concurrency-conflict";

    /// <summary>
    /// The conflict that decides the answer to <paramref name="exception"/>, or null. Looks through causes and through an
    /// AggregateException with exactly one error.
    /// </summary>
    public static ConcurrencyConflictException? Find(Exception? exception)
    {
        var current = exception;
        while (current is not null)
        {
            switch (current)
            {
                case ConcurrencyConflictException conflict:
                    return conflict;
                case UnauthorizedAccessException:
                case TransactionCommitOutcomeUncertainException:
                case AggregateException { InnerExceptions.Count: not 1 }:
                    return null;
                default:
                    current = current.InnerException;
                    break;
            }
        }

        return null;
    }
}
