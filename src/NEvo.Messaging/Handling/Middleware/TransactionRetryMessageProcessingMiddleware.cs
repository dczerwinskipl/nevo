using NEvo.Core;
using NEvo.Messaging.Context;
using NEvo.Messaging.Transactions;
using NEvo.Transactions.Engine;

namespace NEvo.Messaging.Handling.Middleware;

/// <summary>
/// Message chain stage (<see cref="MessageProcessingStage.TransactionRetry"/>): opens the chain's Operation scope and hands an
/// owned, opted-in transaction to the engine's retry loop, which replays the chain only after a confirmed transient rollback.
/// Every attempt runs in a fresh DI scope and child message context.
/// </summary>
public sealed class TransactionRetryMessageProcessingMiddleware : IMessageProcessingMiddleware
{
    private readonly TransactionMessageProcessingMiddleware _transaction;
    private readonly IMessageContextAccessor _accessor;
    private readonly TransactionEngine _engine;

    internal TransactionRetryMessageProcessingMiddleware(
        TransactionMessageProcessingMiddleware transaction,
        IMessageContextAccessor accessor,
        TransactionEngine engine)
    {
        _transaction = Check.Null(transaction);
        _accessor = Check.Null(accessor);
        _engine = Check.Null(engine);
    }

    public async Task<Either<Exception, object>> ExecuteAsync(IMessage message, IMessageContext context,
        Func<Task<Either<Exception, object>>> next, CancellationToken cancellationToken)
    {
        var active = context.GetActiveTransaction();
        var resolution = _transaction.ResolvePolicy(message, active, out var parallel);
        if (resolution.IsLeft)
        {
            var error = resolution.Match(Right: _ => null!, Left: e => e);
            active?.MarkRollbackOnly(error);
            return error;
        }

        var policy = resolution.Match(Right: p => p, Left: e => throw e);
        var ownsTransaction = policy.Propagation == TransactionPropagation.RequiresNew
            || (active is null && policy.Propagation == TransactionPropagation.Required);

        var pending = context.GetFeature<PendingTransactionPolicy>();
        var previous = pending?.Value;
        if (pending is not null)
        {
            pending.Value = (message, policy, parallel);
        }

        try
        {
            var host = MessagingExecutionHost.ForMessage(message, context, next, MessageProcessingStage.TransactionRetry, _accessor,
                prepareChild: child => child.GetFeature<PendingTransactionPolicy>().Value = (message, policy, parallel));
            return await _engine.ExecuteChainAsync(InProcessMessage.TypeOf(message).Name, policy, ownsTransaction, host, cancellationToken);
        }
        finally
        {
            if (pending is not null)
            {
                pending.Value = previous;
            }
        }
    }
}
