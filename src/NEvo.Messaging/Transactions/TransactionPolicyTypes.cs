using NEvo.Messaging.Events;

namespace NEvo.Messaging.Transactions;

/// <summary>
/// Supplies a category default policy (e.g. Command, Query) for a message. Registered by extension packages.
/// </summary>
public interface IMessageTransactionPolicyContributor
{
    bool TryGetDefaultPolicy(IMessage message, EventExecutionMode? eventExecutionMode, out TransactionPolicy policy);
}
