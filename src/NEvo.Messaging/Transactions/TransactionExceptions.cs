namespace NEvo.Messaging.Transactions;

public class TransactionGuaranteeException(string message, Exception? innerException = null)
    : InvalidOperationException(message, innerException);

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
