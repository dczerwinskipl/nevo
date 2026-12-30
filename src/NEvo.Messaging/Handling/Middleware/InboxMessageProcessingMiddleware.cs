using NEvo.Core;
using NEvo.Messaging.Context;
using NEvo.Messaging.Events;

namespace NEvo.Messaging.Handling.Middleware;

public class InboxMessageProcessingMiddleware(IMessageInbox messageInbox, InboxOptions? options = null, EventProcessingOptions? eventOptions = null)
    : IMessageProcessingMiddleware, IMessageProcessingHandlerMiddleware
{
    private readonly IMessageInbox _messageInbox = Check.Null(messageInbox);
    private readonly InboxOptions _options = options ?? new InboxOptions();

    internal InboxOptions Options => _options;

    public async Task<Either<Exception, object>> ExecuteAsync(IMessage message, IMessageContext context, Func<Task<Either<Exception, object>>> next, CancellationToken cancellationToken)
    {
        if (message is IInProcessMessage || !_options.EnableMessageLevel || ReturnsResult(message) || IsParallelEvent(message))
        {
            return await next();
        }

        return await _messageInbox.IsAlreadyProcessedAsync(message, context, cancellationToken)
            .BindAsync(async processed => processed
                ? Either<Exception, object>.Right(Unit.Default)
                : await next().BindAsync(result =>
                    _messageInbox.RegisterProcessedAsync(message, context, cancellationToken)
                        .MapAsync(_ => result)));
    }

    public async Task<Either<Exception, object>> ExecuteAsync(IMessageHandler messageHandler, IMessage message, IMessageContext context, Func<Task<Either<Exception, object>>> next, CancellationToken cancellationToken)
    {
        if (message is IInProcessMessage || !HandlerLevelEnabled(message) || ReturnsResult(message))
        {
            return await next();
        }

        return await _messageInbox.IsAlreadyProcessedAsync(messageHandler, message, context, cancellationToken)
            .BindAsync(async processed => processed
                ? Either<Exception, object>.Right(Unit.Default)
                : await next().BindAsync(result =>
                    _messageInbox.RegisterProcessedAsync(messageHandler, message, context, cancellationToken)
                        .MapAsync(_ => result)));
    }

    private bool HandlerLevelEnabled(IMessage message) =>
        IsParallelEvent(message)
            ? _options.ParallelEventMode == ParallelEventInboxMode.HandlerLevelOnly
            : _options.EnableHandlerLevel;

    private bool IsParallelEvent(IMessage message) =>
        message is Event @event && (eventOptions?.ResolveMode(@event) ?? EventExecutionMode.Sequential) == EventExecutionMode.Parallel;

    private static bool ReturnsResult(IMessage message) =>
        message.GetType().GetInterfaces().Any(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IMessage<>));
}
