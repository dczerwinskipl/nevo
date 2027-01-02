using NEvo.Messaging.Context;

namespace NEvo.Messaging.Operations;

/// <summary>
/// Inheritable feature linking the outer message stage (350) and the inner handler stage (350) across retry attempts
/// of the same top-level <see cref="IRepeatableMessage"/>.
/// </summary>
internal sealed class OperationExecutionFeature
{
    public IMessage? Message { get; init; }
    public DateTimeOffset IdTimestamp { get; init; }
    public string? Caller { get; set; }
    public string? Fingerprint { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public string? StoreKey { get; set; }
    public bool ShouldRecordRefusal { get; set; }
    public bool Replayed { get; set; }
}

/// <summary>Marker registered by <c>AddOperations()</c>.</summary>
internal sealed class OperationsMarker;

/// <summary>
/// Immutable inheritable feature recording the transaction id opened by a message boundary, so operation middleware
/// distinguishes a nested message inside another message's transaction from a dispatch inside an external transaction
/// (such as <see cref="NEvo.Transactions.ITransactionalExecutor"/>) without shared mutable state.
/// </summary>
internal sealed class MessageOwnedTransactionFeature
{
    public Guid TransactionId { get; init; }
}

/// <summary>
/// Internal signal from <see cref="OperationMessageProcessingMiddleware"/> to <c>NEvo.Messaging.Web.HttpResults</c>
/// that an exhausted concurrency race or database timeout on a repeatable operation should answer 503 <c>operation.try-again</c>.
/// </summary>
internal sealed class OperationTryAgainException(Exception innerException)
    : Exception("The operation could not be completed in time. Try again.", innerException)
{
    public const string Code = "operation.try-again";
}
