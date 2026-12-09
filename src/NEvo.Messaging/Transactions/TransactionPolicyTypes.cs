using NEvo.Messaging.Events;
using System.Data;

namespace NEvo.Messaging.Transactions;

public sealed record TransactionOptions(
    IsolationLevel? IsolationLevel = null,
    string? StoreKey = null,
    TransactionRetryMode RetryMode = TransactionRetryMode.Default);

public sealed record ResolvedTransactionPolicy(
    TransactionPropagation Propagation,
    IsolationLevel? IsolationLevel = null,
    string? StoreKey = null,
    TransactionRetryMode RetryMode = TransactionRetryMode.Disabled);

/// <summary>
/// Supplies a category default policy (e.g. Command, Query) for a message. Registered by extension packages.
/// </summary>
public interface IMessageTransactionPolicyContributor
{
    bool TryGetDefaultPolicy(IMessage message, EventExecutionMode? eventExecutionMode, out ResolvedTransactionPolicy policy);
}
