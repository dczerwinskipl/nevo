using System.Data;

namespace NEvo.Transactions;

/// <summary>
/// The transaction policy of both execution paths: direct <see cref="ITransactionalExecutor"/> calls and Messaging
/// (<c>[Transactional(...)]</c> produces it through <c>TransactionalAttribute.ToPolicy()</c>). Null members and
/// <see cref="TransactionRetryMode.Default"/> take the <see cref="TransactionalOptions"/> defaults.
/// </summary>
public sealed record TransactionPolicy(
    TransactionPropagation Propagation = TransactionPropagation.Required,
    IsolationLevel? IsolationLevel = null,
    string? StoreKey = null,
    TransactionRetryMode RetryMode = TransactionRetryMode.Default)
{
    public static TransactionPolicy Required { get; } = new();
    public static TransactionPolicy RequiresNew { get; } = new(TransactionPropagation.RequiresNew);
    public static TransactionPolicy Supports { get; } = new(TransactionPropagation.Supports);
    public static TransactionPolicy Suppress { get; } = new(TransactionPropagation.Suppress);
}
