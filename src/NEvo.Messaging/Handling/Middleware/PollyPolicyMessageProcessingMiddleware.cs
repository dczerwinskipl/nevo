using NEvo.Messaging.Context;
using NEvo.Messaging.Transactions;
using Polly;

namespace NEvo.Messaging.Handling.Middleware;

public interface IPollyMessageHandlingPolicyProvider
{
    public IAsyncPolicy<Either<Exception, object>> For(IMessageHandler handler, IMessage message, IMessageContext context);
}

/// <summary>
/// Executes the handler under a Polly policy. Register it as handler middleware at
/// <see cref="MessageProcessingHandlerStage.Resilience"/>.
/// While a transaction is active it is a strict pass-through (zero retries): re-invoking a handler in the same scope would
/// run against a dirty change tracker or already flushed partial writes. Use transaction retry for transactional work.
/// </summary>
public class PollyPolicyMessageProcessingMiddleware(IPollyMessageHandlingPolicyProvider messageHandlingPolicyProvider) : IMessageProcessingHandlerMiddleware
{
    public async Task<Either<Exception, object>> ExecuteAsync(IMessageHandler messageHandler, IMessage message, IMessageContext context, Func<Task<Either<Exception, object>>> next, CancellationToken cancellationToken)
    {
        if (context.GetActiveTransaction() is not null)
        {
            return await next();
        }

        var policy = messageHandlingPolicyProvider.For(messageHandler, message, context);
        var attempted = false;
        Either<Exception, object> lastResult = default;

        return await policy.ExecuteAsync(async () =>
        {
            // Defense in depth: never re-invoke once a transaction is active (or already doomed) after an earlier attempt.
            if (attempted && context.GetActiveTransaction() is not null)
            {
                return lastResult;
            }

            attempted = true;
            return lastResult = await next();
        });
    }
}
