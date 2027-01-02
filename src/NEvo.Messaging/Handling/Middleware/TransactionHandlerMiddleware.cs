using Microsoft.Extensions.DependencyInjection;
using NEvo.Core;
using NEvo.Messaging.Context;
using NEvo.Messaging.Events;
using NEvo.Messaging.Transactions;
using NEvo.Transactions.Engine;

namespace NEvo.Messaging.Handling.Middleware;

/// <summary>
/// Handler-level transaction boundary (<see cref="MessageProcessingHandlerStage.Transaction"/>) for event handlers.
/// Sequential handlers without an explicit handler rule or <see cref="TransactionalAttribute"/> take part in the event's
/// boundary; explicit <c>RequiresNew</c> / <c>Suppress</c> run the rest of the handler pipeline in an isolated child scope.
/// Parallel handlers already run in an isolated scope, so no second scope is created for them. The boundary decision itself
/// is made by the transaction engine.
/// Single-handler messages (commands, queries) are resolved at the message boundary and pass through.
/// Registered by <c>AddTransactionalMessaging()</c>.
/// </summary>
public sealed class TransactionHandlerMiddleware : IMessageProcessingHandlerMiddleware
{
    private readonly TransactionPolicyResolver _resolver;
    private readonly TransactionalMessagingOptions _options;
    private readonly IMessageContextAccessor _contextAccessor;
    private readonly IServiceProvider _serviceProvider;
    private readonly TransactionEngine _engine;
    private readonly EventProcessingOptions? _eventOptions;
    private Exception? _orderingError;
    private bool _orderingValidated;

    internal TransactionHandlerMiddleware(
        TransactionPolicyResolver resolver,
        TransactionalMessagingOptions options,
        IMessageContextAccessor contextAccessor,
        IServiceProvider serviceProvider,
        TransactionEngine engine,
        EventProcessingOptions? eventOptions = null)
    {
        _resolver = Check.Null(resolver);
        _options = Check.Null(options);
        _contextAccessor = Check.Null(contextAccessor);
        _serviceProvider = Check.Null(serviceProvider);
        _engine = Check.Null(engine);
        _eventOptions = eventOptions;
    }

    public async Task<Either<Exception, object>> ExecuteAsync(IMessageHandler messageHandler, IMessage message, IMessageContext context, Func<Task<Either<Exception, object>>> next, CancellationToken cancellationToken)
    {
        if (message is not Event @event)
        {
            return await next();
        }

        if (ValidateOrdering() is { } orderingError)
        {
            return orderingError;
        }

        var mode = _eventOptions?.ResolveMode(@event) ?? EventExecutionMode.Sequential;
        var handlerType = messageHandler.HandlerDescription.HandlerType;
        var handlerMethod = messageHandler.HandlerDescription.Method;

        if (mode == EventExecutionMode.Sequential && !HasExplicitPolicy(handlerType, handlerMethod))
        {
            return await next();
        }

        var active = TransactionEngine.FindActiveIn(context.ServiceProvider);
        var policy = _resolver.ResolveHandlerPolicy(handlerType, mode, handlerMethod, active?.Boundary);

        return await policy.MatchAsync(
            RightAsync: async resolved =>
            {
                var result = await _engine.ExecuteBoundaryAsync(
                    new BoundaryRequest(
                        handlerType.Name,
                        resolved with { RetryMode = TransactionRetryMode.Disabled },
                        active,
                        // An owned handler transaction runs as one attempt and never retries (full-transaction retry belongs
                        // to the message boundary), so observers see its Attempt with WillRetry = false.
                        UseAttempts: true,
                        Isolated: active is null && TransactionEngine.HasForeignTransaction(context.ServiceProvider),
                        KeepsJoinedTransaction: MessagingTransactionSupport.IsIsolatedOnlyFailure),
                    MessagingExecutionHost.ForHandler(messageHandler, message, context, next, _contextAccessor,
                        outerTransactionId: active?.Boundary.TransactionId),
                    cancellationToken);
                return mode == EventExecutionMode.Sequential
                       && resolved.Propagation is TransactionPropagation.RequiresNew or TransactionPropagation.Suppress
                    ? result.MapLeft(ex => ex is OperationCanceledException or IsolatedHandlerException
                        ? ex
                        : new IsolatedHandlerException(handlerType, resolved.Propagation, ex))
                    : result;
            },
            Left: exception =>
            {
                // A nested operation that cannot even resolve its policy is a failure inside the active transaction.
                active?.Boundary.MarkRollbackOnly(exception);
                return Either<Exception, object>.Left(exception);
            });
    }

    private bool HasExplicitPolicy(Type handlerType, System.Reflection.MethodInfo? handlerMethod)
        => _options.TryGetHandlerRule(handlerType, out _) || TransactionalMetadata.Get(handlerType, handlerMethod) is not null;

    private Exception? ValidateOrdering()
    {
        if (!_orderingValidated)
        {
            _orderingError = MessagingTransactionSupport.ValidateInboxOrdering(
                _serviceProvider.GetServices<MessageProcessingHandlerMiddlewareConfig>(),
                typeof(TransactionHandlerMiddleware),
                "handler-level");
            _orderingValidated = true;
        }

        return _orderingError;
    }
}
