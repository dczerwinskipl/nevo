using System.Collections.Concurrent;
using System.Reflection;
using NEvo.Core;
using NEvo.Messaging.Context;
using NEvo.Messaging.Handling.Strategies;

namespace NEvo.Messaging.Handling;

/// <summary>
/// Continues the message-level pipeline in the scope it is resolved from: runs only the middleware ordered strictly after
/// <c>afterStage</c>, then the processing strategy. Used by boundaries that re-execute the rest of the pipeline in an
/// isolated child scope with a child context (<c>RequiresNew</c>, <c>Suppress</c>, transaction retry attempts).
/// </summary>
internal interface IMessagePipelineExecutor
{
    Task<Either<Exception, object>> ExecuteAsync(IMessage message, IMessageContext context, int afterStage, CancellationToken cancellationToken);
}

/// <summary>
/// Continues the handler-level pipeline in the scope it is resolved from: runs only the handler middleware ordered strictly
/// after <c>afterStage</c>, then the handler itself.
/// </summary>
internal interface IMessageHandlerPipelineExecutor
{
    Task<Either<Exception, object>> ExecuteAsync(IMessageHandler handler, IMessage message, IMessageContext context, int afterStage, CancellationToken cancellationToken);
}

internal sealed class MessagePipelineExecutor(
    IMessageProcessingStrategyFactory strategyFactory,
    IEnumerable<MessageProcessingMiddlewareConfig> middlewareConfigs) : IMessagePipelineExecutor
{
    private static readonly ConcurrentDictionary<Type, Type?> ResultTypes = new();
    private static readonly MethodInfo ProcessWithResultMethod = typeof(MessagePipelineExecutor)
        .GetMethod(nameof(ProcessWithResultAsync), BindingFlags.NonPublic | BindingFlags.Instance)!;

    private readonly IMessageProcessingStrategyFactory _strategyFactory = Check.Null(strategyFactory);
    private readonly MessageProcessingMiddlewareConfig[] _middlewareConfigs = Check.Null(middlewareConfigs).ToArray();

    public async Task<Either<Exception, object>> ExecuteAsync(IMessage message, IMessageContext context, int afterStage, CancellationToken cancellationToken)
    {
        try
        {
            var pipeline = new MiddlewareHandler<(IMessage Message, IMessageContext Context), Either<Exception, object>>(
                _middlewareConfigs.Where(config => config.Order > afterStage));

            return await pipeline.ExecuteAsync((_, token) => ProcessAsync(message, context, token), (message, context), cancellationToken);
        }
        catch (Exception exception)
        {
            return exception;
        }
    }

    private Task<Either<Exception, object>> ProcessAsync(IMessage message, IMessageContext context, CancellationToken cancellationToken)
    {
        var resultType = ResultTypes.GetOrAdd(message.GetType(), static type => type.GetInterfaces()
            .FirstOrDefault(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IMessage<>))?
            .GetGenericArguments()[0]);

        return resultType is null
            ? ProcessWithoutResultAsync(message, context, cancellationToken)
            : (Task<Either<Exception, object>>)ProcessWithResultMethod.MakeGenericMethod(resultType).Invoke(this, [message, context, cancellationToken])!;
    }

    private async Task<Either<Exception, object>> ProcessWithoutResultAsync(IMessage message, IMessageContext context, CancellationToken cancellationToken)
        => (await _strategyFactory.CreateForMessage(message, context).ProcessMessageAsync(message, context, cancellationToken))
            .Map(unit => (object)unit);

    private async Task<Either<Exception, object>> ProcessWithResultAsync<TResult>(IMessage message, IMessageContext context, CancellationToken cancellationToken)
    {
        var typed = (IMessage<TResult>)message;
        return (await _strategyFactory.CreateForMessageWithResult(typed, context).ProcessMessageWithResultAsync(typed, context, cancellationToken))
            .Map(value => (object)value!);
    }
}

internal sealed class MessageHandlerPipelineExecutor(
    IEnumerable<MessageProcessingHandlerMiddlewareConfig> middlewareConfigs) : IMessageHandlerPipelineExecutor
{
    private readonly MessageProcessingHandlerMiddlewareConfig[] _middlewareConfigs = Check.Null(middlewareConfigs).ToArray();

    public async Task<Either<Exception, object>> ExecuteAsync(IMessageHandler handler, IMessage message, IMessageContext context, int afterStage, CancellationToken cancellationToken)
    {
        try
        {
            var pipeline = new MiddlewareHandler<(IMessageHandler MessageHandler, IMessage Message, IMessageContext Context), Either<Exception, object>>(
                _middlewareConfigs.Where(config => config.Order > afterStage));

            return await pipeline.ExecuteAsync((_, token) => handler.HandleAsync(message, context, token), (handler, message, context), cancellationToken);
        }
        catch (Exception exception)
        {
            return exception;
        }
    }
}
