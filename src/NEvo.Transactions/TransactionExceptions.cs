namespace NEvo.Transactions;

/// <summary>A transactional guarantee cannot be met (for example a store or isolation mismatch when joining).</summary>
public class TransactionGuaranteeException(string message, Exception? innerException = null)
    : InvalidOperationException(message, innerException);

/// <summary>Transactions are not configured as the requested policy needs (for example no transaction provider is registered).</summary>
public class TransactionConfigurationException(string message, Exception? innerException = null)
    : InvalidOperationException(message, innerException);

/// <summary>The transaction was marked rollback-only (strict AbortOnly) and was rolled back instead of committed.</summary>
public class TransactionAbortedException(Guid transactionId, string message, Exception? innerException = null)
    : InvalidOperationException(message, innerException)
{
    public Guid TransactionId { get; } = transactionId;
}

/// <summary>COMMIT was submitted but its outcome is unknown. Never retried.</summary>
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
