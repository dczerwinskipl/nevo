using NEvo.Core;
using NEvo.Messaging.Context;
using NEvo.Messaging.Handling;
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
        => message is Event && _options.ResolveMode(message.GetType()) == EventExecutionMode.Sequential;

    protected override async Task<IEnumerable<Either<Exception, Unit>>> HandleAsync(IEnumerable<IMessageHandler> messageHandlers, IMessage message, IMessageContext context, CancellationToken cancellationToken)
        => await HandleSequentiallyAsync(messageHandlers, message, context, cancellationToken).ToListAsync(cancellationToken);

    private async IAsyncEnumerable<Either<Exception, Unit>> HandleSequentiallyAsync(IEnumerable<IMessageHandler> messageHandlers, IMessage message, IMessageContext context, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        foreach (var handler in messageHandlers)
        {
            var result = await HandleAsync(handler, message, context, cancellationToken);
            yield return result;

            if (_options.StopOnFirstFailureWhenNonTransactional && result.IsLeft)
            {
                yield break;
            }
        }
    }
}
