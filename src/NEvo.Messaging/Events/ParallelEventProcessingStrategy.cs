using Microsoft.Extensions.DependencyInjection;
using NEvo.Core;
using NEvo.Messaging.Context;
using NEvo.Messaging.Handling;
using NEvo.Transactions.Engine;

namespace NEvo.Messaging.Events;

/// <summary>
/// Runs every handler concurrently. Each handler gets its own <see cref="AsyncServiceScope"/>, a child message context bound
/// to that scope, and its own handler middleware chain resolved from that scope.
/// </summary>
public class ParallelEventProcessingStrategy(
    IMessageHandlerRegistry messageHandlerRegistry,
    IMessageContextAccessor messageContextAccessor,
    EventProcessingOptions options
) : EventProcessingStrategyBase(messageHandlerRegistry, Array.Empty<MessageProcessingHandlerMiddlewareConfig>())
{
    private readonly IMessageContextAccessor _messageContextAccessor = Check.Null(messageContextAccessor);
    private readonly EventProcessingOptions _options = Check.Null(options);

    public override bool ShouldApply(IMessage message, IMessageContext context)
        => message is Event @event && _options.ResolveMode(@event) == EventExecutionMode.Parallel;

    protected override async Task<IEnumerable<Either<Exception, Unit>>> HandleAsync(IEnumerable<IMessageHandler> messageHandlers, IMessage message, IMessageContext context, CancellationToken cancellationToken)
    {
        var tasks = messageHandlers.Select(handler => HandleIsolatedAsync(handler, message, context, cancellationToken)).ToArray();
        return await Task.WhenAll(tasks);
    }

    private async Task<Either<Exception, Unit>> HandleIsolatedAsync(IMessageHandler handler, IMessage message, IMessageContext parentContext, CancellationToken cancellationToken)
    {
        // Yield first so the scope and AsyncLocal binding are created on the task's own flow, never on the caller's.
        await Task.Yield();

        try
        {
            await using var scope = parentContext.ServiceProvider.CreateAsyncScope();
            var childContext = parentContext.CreateChildContext(scope.ServiceProvider);
            childContext.MarkAsIsolatedHandlerScope();
            using var binding = _messageContextAccessor.BeginScope(childContext);

            var middleware = new MiddlewareHandler<(IMessageHandler MessageHandler, IMessage Message, IMessageContext Context), Either<Exception, object>>(
                scope.ServiceProvider.GetServices<MessageProcessingHandlerMiddlewareConfig>());

            // A transaction of the publisher is never visible in the handler's own scope.
            return await TransactionEngine.RunIsolatedAsync(
                () => handler.HandlerDescription?.HandlerType.Name,
                scope.ServiceProvider,
                () => HandleAsync(middleware, handler, message, childContext, cancellationToken));
        }
        catch (Exception exception)
        {
            return exception;
        }
    }
}
