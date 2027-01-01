using NEvo.Core;
using NEvo.Messaging.Context;
using NEvo.Messaging.Handling.Strategies;
using NEvo.Messaging.Operations;
using NEvo.Messaging.Transactions;

namespace NEvo.Messaging.Handling;

public class MessageProcessor(
    IMessageProcessingStrategyFactory messageProcessingStrategyFactory,
    IMiddlewareHandler<(IMessage message, IMessageContext), Either<Exception, object>> messageProcessingMiddleware
    ) : IMessageProcessor
{
    private readonly IMessageProcessingStrategyFactory _messageProcessingStrategyFactory = Check.Null(messageProcessingStrategyFactory);
    private readonly IMiddlewareHandler<(IMessage Message, IMessageContext MessageContext), Either<Exception, object>> _messageProcessingMiddleware = Check.Null(messageProcessingMiddleware);

    public MessageProcessor(
        IMessageProcessingStrategyFactory messageProcessingStrategyFactory,
        IEnumerable<MessageProcessingMiddlewareConfig> messageProcessingMiddlewares
    ) : this(
        messageProcessingStrategyFactory,
        new MiddlewareHandler<(IMessage message, IMessageContext), Either<Exception, object>>(messageProcessingMiddlewares)
    )
    {
    }

    public async Task<Either<Exception, Unit>> ProcessMessageAsync(IMessage message, IMessageContext context, CancellationToken cancellationToken)
    {
        if (UnwiredTransactionalMessage(message, context) is { } configurationError)
        {
            return configurationError;
        }

        var depth = context?.GetFeature<MessageProcessingDepthFeature>();
        if (depth is not null)
        {
            depth.Depth++;
        }

        try
        {
            var result = await _messageProcessingMiddleware.ExecuteAsync(
                async (input, cancellationToken) => (await _messageProcessingStrategyFactory
                                                                .CreateForMessage(message, context!)
                                                                .ProcessMessageAsync(message, context!, cancellationToken))
                                                                .Map(unit => (object)unit),
                (message, context!),
                cancellationToken
            );
            return result.Map(_ => Unit.Default);
        }
        finally
        {
            if (depth is not null)
            {
                depth.Depth--;
            }
        }
    }

    public async Task<Either<Exception, TResult>> ProcessMessageAsync<TResult>(IMessage<TResult> message, IMessageContext context, CancellationToken cancellationToken)
    {
        if (UnwiredTransactionalMessage(message, context) is { } configurationError)
        {
            return configurationError;
        }

        var depth = context?.GetFeature<MessageProcessingDepthFeature>();
        if (depth is not null)
        {
            depth.Depth++;
        }

        try
        {
            var result = await _messageProcessingMiddleware.ExecuteAsync(
                async (input, cancellationToken) => (await _messageProcessingStrategyFactory
                                                                .CreateForMessageWithResult(message, context!)
                                                                .ProcessMessageWithResultAsync(message, context!, cancellationToken))
                                                                .Map(value => (object)value!),
                (message, context!),
                cancellationToken
            );
            return result.Map(o => (TResult)o);
        }
        finally
        {
            if (depth is not null)
            {
                depth.Depth--;
            }
        }
    }

    // A message demanding a transaction or repeatable-operation tracking must not silently run without its registration.
    private static Exception? UnwiredTransactionalMessage(IMessage message, IMessageContext context)
    {
        if (TransactionalMetadata.RequiresTransaction(message.GetType())
            && context.ServiceProvider?.GetService(typeof(TransactionalMessagingMarker)) is null)
        {
            return new TransactionConfigurationException(
                $"Message '{message.GetType().Name}' declares [Transactional] requiring a transaction, but transactional messaging is not registered (AddTransactionalMessaging()).");
        }

        if (message is IRepeatableMessage
            && context.ServiceProvider?.GetService(typeof(OperationsMarker)) is null)
        {
            return new InvalidOperationException(
                $"Message '{message.GetType().Name}' implements IRepeatableMessage, but repeatable operations are not registered (AddOperations()).");
        }

        return null;
    }
}