using NEvo.Core;
using NEvo.Messaging.Context;

namespace NEvo.Messaging.Transactions;

/// <summary>
/// Per-message-context holder of the active transaction. Never inherited by child contexts,
/// so isolated scopes cannot observe or join a parent transaction.
/// </summary>
internal sealed class TransactionExecutionContext : ITransactionContext, INonInheritableMessageContextFeature
{
    public ITransactionBoundary? CurrentTransaction { get; private set; }
    internal (IMessage Message, ResolvedTransactionPolicy Policy, bool Parallel)? PendingPolicy { get; set; }
    internal TransactionCompletionState? CompletionState { get; set; }

    internal void Attach(ITransactionBoundary boundary) => CurrentTransaction = Check.Null(boundary);

    internal void Detach() => CurrentTransaction = null;

    public void MarkRollbackOnly(Exception? reason = null) => CurrentTransaction?.MarkRollbackOnly(reason);
}

public static class MessageContextExtensions
{
    /// <summary>
    /// Returns the transaction context of the current message execution scope.
    /// Never null; <see cref="ITransactionContext.IsActive"/> is false when no transaction is active.
    /// </summary>
    public static ITransactionContext GetTransactionContext(this IMessageContext context)
        => Check.Null(context).GetFeature<TransactionExecutionContext>();

    /// <summary>
    /// The active transaction of <paramref name="context"/>, or null. Tolerates contexts that return no feature
    /// (e.g. test doubles), so callers on the non-transactional path never fail.
    /// </summary>
    internal static ITransactionBoundary? GetActiveTransaction(this IMessageContext context)
        => context.GetFeature<TransactionExecutionContext>()?.CurrentTransaction;
}
