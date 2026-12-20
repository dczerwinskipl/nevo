namespace NEvo.Messaging.Transactions;

public class TransactionGuaranteeException(string message, Exception? innerException = null)
    : InvalidOperationException(message, innerException);

/// <summary>
/// Wraps the failure of a sequential event handler that ran in an isolated boundary
/// (<see cref="TransactionPropagation.RequiresNew"/> or <see cref="TransactionPropagation.Suppress"/>).
/// It appears inside the event's <see cref="AggregateException"/>. When every failure of an event is an
/// <see cref="IsolatedHandlerException"/>, a joined outer transaction is NOT marked rollback-only,
/// so the publisher decides. The original failure is <see cref="Exception.InnerException"/>.
/// Cancellation (<see cref="OperationCanceledException"/>) is never wrapped.
/// </summary>
public sealed class IsolatedHandlerException(
    Type handlerType,
    TransactionPropagation propagation,
    Exception innerException)
    : Exception($"Isolated event handler '{handlerType.Name}' ({propagation}) failed.", innerException)
{
    public Type HandlerType { get; } = handlerType;
    public TransactionPropagation Propagation { get; } = propagation;
}

public class TransactionConfigurationException(string message, Exception? innerException = null)
    : InvalidOperationException(message, innerException);

public class TransactionAbortedException(Guid transactionId, string message, Exception? innerException = null)
    : InvalidOperationException(message, innerException)
{
    public Guid TransactionId { get; } = transactionId;
}

public class TransactionCommitOutcomeUncertainException(
    Guid transactionId,
    string message,
    Exception innerException,
    Exception? cleanupException = null)
    : Exception(message, innerException)
{
    public Guid TransactionId { get; } = transactionId;
    public Exception? CleanupException { get; } = cleanupException;
}

public class DuplicateMessageProcessingException(
    Guid messageId,
    string? handlerKey,
    string message,
    Exception? innerException = null)
    : InvalidOperationException(message, innerException)
{
    public Guid MessageId { get; } = messageId;
    public string? HandlerKey { get; } = handlerKey;
}
