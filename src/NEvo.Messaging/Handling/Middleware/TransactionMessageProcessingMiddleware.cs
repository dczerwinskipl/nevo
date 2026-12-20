using Microsoft.Extensions.DependencyInjection;
using NEvo.Core;
using NEvo.Messaging.Context;
using NEvo.Messaging.Events;
using NEvo.Messaging.Transactions;

namespace NEvo.Messaging.Handling.Middleware;

/// <summary>
/// Message-level transaction boundary (<see cref="MessageProcessingStage.Transaction"/>). Resolves the message policy and
/// joins the active transaction (after a pre-nested-dispatch checkpoint), opens a root transaction, or runs the rest of
/// the pipeline in an isolated child scope for <c>RequiresNew</c> / <c>Suppress</c> while an outer transaction is active.
/// Registered by <c>AddTransactionalMessaging()</c>.
/// </summary>
public sealed class TransactionMessageProcessingMiddleware : IMessageProcessingMiddleware
{
    private readonly TransactionPolicyResolver _resolver;
    private readonly IMessageHandlerRegistry _handlerRegistry;
    private readonly IMessageContextAccessor _contextAccessor;
    private readonly IServiceProvider _serviceProvider;
    private readonly EventProcessingOptions? _eventOptions;
    private Exception? _orderingError;
    private bool _orderingValidated;

    internal TransactionMessageProcessingMiddleware(
        TransactionPolicyResolver resolver,
        IMessageHandlerRegistry handlerRegistry,
        IMessageContextAccessor contextAccessor,
        IServiceProvider serviceProvider,
        EventProcessingOptions? eventOptions = null)
    {
        _resolver = Check.Null(resolver);
        _handlerRegistry = Check.Null(handlerRegistry);
        _contextAccessor = Check.Null(contextAccessor);
        _serviceProvider = Check.Null(serviceProvider);
        _eventOptions = eventOptions;
    }

    public async Task<Either<Exception, object>> ExecuteAsync(IMessage message, IMessageContext context, Func<Task<Either<Exception, object>>> next, CancellationToken cancellationToken)
    {
        if (ValidateOrdering() is { } orderingError)
        {
            return orderingError;
        }

        var active = context.GetActiveTransaction();
        var feature = context.GetFeature<TransactionExecutionContext>();
        if (feature.PendingPolicy is { } pending && ReferenceEquals(pending.Message, message))
        {
            feature.PendingPolicy = null;
            return await ExecuteAsync(pending.Policy, message, context, active, pending.Parallel, next, cancellationToken);
        }

        var policy = ResolvePolicy(message, active, out var isParallelEvent);

        return await policy.MatchAsync(
            RightAsync: resolved => ExecuteAsync(resolved, message, context, active, isParallelEvent, next, cancellationToken),
            Left: exception =>
            {
                // A nested operation that cannot even resolve its policy is a failure inside the active transaction.
                active?.MarkRollbackOnly(exception);
                return Either<Exception, object>.Left(exception);
            });
    }

    internal Either<Exception, ResolvedTransactionPolicy> ResolvePolicy(IMessage message, ITransactionBoundary? active, out bool parallel)
    {
        var mode = message is Event @event ? _eventOptions?.ResolveMode(@event) ?? EventExecutionMode.Sequential : (EventExecutionMode?)null;
        parallel = mode == EventExecutionMode.Parallel;
        var (handlerType, handlerMethod) = message is Event ? default : SingleHandler(message);
        return _resolver.ResolveMessagePolicy(message, mode, handlerType, handlerMethod, active);
    }

    private async Task<Either<Exception, object>> ExecuteAsync(
        ResolvedTransactionPolicy policy,
        IMessage message,
        IMessageContext context,
        ITransactionBoundary? active,
        bool isParallelEvent,
        Func<Task<Either<Exception, object>>> next,
        CancellationToken cancellationToken)
    {
        switch (policy.Propagation)
        {
            case TransactionPropagation.Required or TransactionPropagation.Supports when active is not null:
                // Pre-nested-dispatch checkpoint: flush the outer work so the joined operation can read it.
                var checkpoint = await active.CheckpointAsync(cancellationToken);
                if (checkpoint.IsLeft)
                {
                    var checkpointError = checkpoint.Match(Right: _ => null!, Left: e => e);
                    active.MarkRollbackOnly(checkpointError);
                    return checkpointError;
                }

                return await TransactionBoundaryRunner.JoinAsync(active, next);

            case TransactionPropagation.Required:
                return await TransactionBoundaryRunner.RunInNewTransactionAsync(context.ServiceProvider, policy, context, next, cancellationToken);

            case TransactionPropagation.RequiresNew when active is not null:
                return await RunIsolatedAsync(message, context, cancellationToken, (scopeProvider, childContext, continuation)
                    => TransactionBoundaryRunner.RunInNewTransactionAsync(scopeProvider, policy, childContext, continuation, cancellationToken));

            case TransactionPropagation.RequiresNew:
                return await TransactionBoundaryRunner.RunInNewTransactionAsync(context.ServiceProvider, policy, context, next, cancellationToken);

            // A parallel event never joins: every handler already runs in its own isolated scope and child context,
            // so the extra message-level scope is skipped.
            case TransactionPropagation.Suppress when active is not null && !isParallelEvent:
                return await RunIsolatedAsync(message, context, cancellationToken, (_, _, continuation) => continuation());

            default:
                return await next();
        }
    }

    private async Task<Either<Exception, object>> RunIsolatedAsync(
        IMessage message,
        IMessageContext context,
        CancellationToken cancellationToken,
        Func<IServiceProvider, IMessageContext, Func<Task<Either<Exception, object>>>, Task<Either<Exception, object>>> boundary)
    {
        try
        {
            await using var scope = context.ServiceProvider.CreateAsyncScope();
            var childContext = context.CreateChildContext(scope.ServiceProvider);
            using var binding = _contextAccessor.BeginScope(childContext);

            var executor = scope.ServiceProvider.GetRequiredService<IMessagePipelineExecutor>();
            return await boundary(
                scope.ServiceProvider,
                childContext,
                () => executor.ExecuteAsync(message, childContext, MessageProcessingStage.Transaction, cancellationToken));
        }
        catch (Exception exception)
        {
            return exception;
        }
    }

    private (Type? HandlerType, System.Reflection.MethodInfo? Method) SingleHandler(IMessage message)
        => _handlerRegistry.GetMessageHandler(message).Match(
            Right: handler => (handler.HandlerDescription.HandlerType, handler.HandlerDescription.Method),
            Left: _ => ((Type?)null, (System.Reflection.MethodInfo?)null));

    private Exception? ValidateOrdering()
    {
        if (!_orderingValidated)
        {
            _orderingError = TransactionBoundaryRunner.ValidateInboxOrdering(
                _serviceProvider.GetServices<MessageProcessingMiddlewareConfig>(),
                typeof(TransactionMessageProcessingMiddleware),
                "message-level");
            _orderingValidated = true;
        }

        return _orderingError;
    }
}
