using Microsoft.Extensions.DependencyInjection;
using NEvo.Core;
using NEvo.Messaging.Context;
using NEvo.Messaging.Events;
using NEvo.Messaging.Transactions;
using NEvo.Transactions.Engine;

namespace NEvo.Messaging.Handling.Middleware;

/// <summary>
/// Message-level transaction boundary (<see cref="MessageProcessingStage.Transaction"/>). Resolves the message policy and hands
/// the boundary decision to the transaction engine: join the active transaction (after a pre-nested-dispatch checkpoint), open
/// a root transaction, or run the rest of the pipeline in an isolated child scope for <c>RequiresNew</c> / <c>Suppress</c>
/// while an outer transaction is active. Registered by <c>AddTransactionalMessaging()</c>.
/// </summary>
public sealed class TransactionMessageProcessingMiddleware : IMessageProcessingMiddleware
{
    private readonly TransactionPolicyResolver _resolver;
    private readonly IMessageHandlerRegistry _handlerRegistry;
    private readonly IMessageContextAccessor _contextAccessor;
    private readonly IServiceProvider _serviceProvider;
    private readonly TransactionEngine _engine;
    private readonly EventProcessingOptions? _eventOptions;
    private Exception? _orderingError;
    private bool _orderingValidated;

    internal TransactionMessageProcessingMiddleware(
        TransactionPolicyResolver resolver,
        IMessageHandlerRegistry handlerRegistry,
        IMessageContextAccessor contextAccessor,
        IServiceProvider serviceProvider,
        TransactionEngine engine,
        EventProcessingOptions? eventOptions = null)
    {
        _resolver = Check.Null(resolver);
        _handlerRegistry = Check.Null(handlerRegistry);
        _contextAccessor = Check.Null(contextAccessor);
        _serviceProvider = Check.Null(serviceProvider);
        _engine = Check.Null(engine);
        _eventOptions = eventOptions;
    }

    public async Task<Either<Exception, object>> ExecuteAsync(IMessage message, IMessageContext context, Func<Task<Either<Exception, object>>> next, CancellationToken cancellationToken)
    {
        if (ValidateOrdering() is { } orderingError)
        {
            return orderingError;
        }

        var active = TransactionEngine.FindActiveIn(context.ServiceProvider);
        var pending = context.GetFeature<PendingTransactionPolicy>();
        if (pending?.Value is { } resolvedEarlier && ReferenceEquals(resolvedEarlier.Message, message))
        {
            pending.Value = null;
            return await ExecuteAsync(resolvedEarlier.Policy, message, context, active, resolvedEarlier.Parallel, next, cancellationToken);
        }

        var policy = ResolvePolicy(message, active?.Boundary, out var isParallelEvent);

        return await policy.MatchAsync(
            RightAsync: resolved => ExecuteAsync(resolved, message, context, active, isParallelEvent, next, cancellationToken),
            Left: exception =>
            {
                // A nested operation that cannot even resolve its policy is a failure inside the active transaction.
                active?.Boundary.MarkRollbackOnly(exception);
                return Either<Exception, object>.Left(exception);
            });
    }

    internal Either<Exception, TransactionPolicy> ResolvePolicy(IMessage message, ITransactionBoundary? active, out bool parallel)
    {
        var mode = message is Event @event ? _eventOptions?.ResolveMode(@event) ?? EventExecutionMode.Sequential : (EventExecutionMode?)null;
        parallel = mode == EventExecutionMode.Parallel;
        var (handlerType, handlerMethod) = message is Event ? default : SingleHandler(message);
        return _resolver.ResolveMessagePolicy(message, mode, handlerType, handlerMethod, active);
    }

    // A parallel event never isolates a Suppress boundary: every handler already runs in its own isolated scope and child
    // context, so the extra message-level scope is skipped.
    private Task<Either<Exception, object>> ExecuteAsync(
        TransactionPolicy policy,
        IMessage message,
        IMessageContext context,
        TransactionHolder? active,
        bool isParallelEvent,
        Func<Task<Either<Exception, object>>> next,
        CancellationToken cancellationToken)
        => _engine.ExecuteBoundaryAsync(
            new BoundaryRequest(
                InProcessMessage.TypeOf(message).Name,
                policy,
                active,
                IsolateSuppress: !isParallelEvent,
                Isolated: active is null && TransactionEngine.HasForeignTransaction(context.ServiceProvider),
                CheckpointOnJoin: true,
                KeepsJoinedTransaction: MessagingTransactionSupport.IsIsolatedOnlyFailure),
            MessagingExecutionHost.ForMessage(message, context, next, MessageProcessingStage.Transaction, _contextAccessor,
                outerTransactionId: active?.Boundary.TransactionId),
            cancellationToken);

    private (Type? HandlerType, System.Reflection.MethodInfo? Method) SingleHandler(IMessage message)
        => _handlerRegistry.GetMessageHandler(message).Match(
            Right: handler => (handler.HandlerDescription.HandlerType, handler.HandlerDescription.Method),
            Left: _ => ((Type?)null, (System.Reflection.MethodInfo?)null));

    private Exception? ValidateOrdering()
    {
        if (!_orderingValidated)
        {
            _orderingError = MessagingTransactionSupport.ValidateInboxOrdering(
                _serviceProvider.GetServices<MessageProcessingMiddlewareConfig>(),
                typeof(TransactionMessageProcessingMiddleware),
                "message-level");
            _orderingValidated = true;
        }

        return _orderingError;
    }
}
