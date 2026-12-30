using NEvo.Core;
using NEvo.Messaging.Context;
using NEvo.Messaging.Handling;
using NEvo.Messaging.Transactions;
using System.Runtime.CompilerServices;

namespace NEvo.Messaging.Events;

public class SequentialEventProcessingStrategy : EventProcessingStrategyBase
{
    private readonly EventProcessingOptions _options;

    public SequentialEventProcessingStrategy(
        IMessageHandlerRegistry messageHandlerRegistry,
        IMiddlewareHandler<(IMessageHandler MessageHandler, IMessage Message, IMessageContext Context), Either<Exception, object>> messageProcessingMiddleware,
        EventProcessingOptions options
    ) : base(messageHandlerRegistry, messageProcessingMiddleware)
    {
        _options = Check.Null(options);
    }

    public SequentialEventProcessingStrategy(
       IMessageHandlerRegistry messageHandlerRegistry,
       IEnumerable<MessageProcessingHandlerMiddlewareConfig> messageProcessingHandlerMiddlewares,
       EventProcessingOptions options
    ) : this(
        messageHandlerRegistry,
        new MiddlewareHandler<(IMessageHandler MessageHandler, IMessage Message, IMessageContext Context), Either<Exception, object>>(messageProcessingHandlerMiddlewares),
        options
    )
    {
    }

    public override bool ShouldApply(IMessage message, IMessageContext context)
        => message is Event @event && _options.ResolveMode(@event) == EventExecutionMode.Sequential;

    protected override async Task<IEnumerable<Either<Exception, Unit>>> HandleAsync(IEnumerable<IMessageHandler> messageHandlers, IMessage message, IMessageContext context, CancellationToken cancellationToken)
        => await HandleSequentiallyAsync(messageHandlers, message, context, cancellationToken).ToListAsync(cancellationToken);

    private async IAsyncEnumerable<Either<Exception, Unit>> HandleSequentiallyAsync(IEnumerable<IMessageHandler> messageHandlers, IMessage message, IMessageContext context, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        foreach (var handler in messageHandlers)
        {
            var result = await HandleAsync(handler, message, context, cancellationToken);
            yield return result;

            // A doomed shared transaction cannot commit anyway: skip the remaining handlers.
            if (context.GetActiveTransaction() is { IsRollbackOnly: true })
            {
                yield break;
            }

            // An in-process message stops at the first failure whatever the host configured, also without a transaction.
            var stopsOnFailure = message is IInProcessMessage
                || (_options.StopOnFirstFailureWhenNonTransactional && context.GetActiveTransaction() is null);
            if (result.IsLeft && stopsOnFailure)
            {
                yield break;
            }
        }
    }
}
