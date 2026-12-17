using Microsoft.Extensions.DependencyInjection;
using NEvo.Core;
using NEvo.Messaging.Context;
using NEvo.Messaging.Events;
using NEvo.Messaging.Transactions;

namespace NEvo.Messaging.Handling.Middleware;

/// <summary>
/// Handler-level transaction boundary (<see cref="MessageProcessingHandlerStage.Transaction"/>) for event handlers.
/// Sequential handlers without an explicit handler rule or <see cref="TransactionalAttribute"/> take part in the event's
/// boundary; explicit <c>RequiresNew</c> / <c>Suppress</c> run the rest of the handler pipeline in an isolated child scope.
/// Parallel handlers already run in an isolated scope, so no second scope is created for them.
/// Single-handler messages (commands, queries) are resolved at the message boundary and pass through.
/// Registered by <c>AddTransactionalMessaging()</c>.
/// </summary>
public sealed class TransactionHandlerMiddleware : IMessageProcessingHandlerMiddleware
{
    private readonly TransactionPolicyResolver _resolver;
    private readonly TransactionalMessagingOptions _options;
    private readonly IMessageContextAccessor _contextAccessor;
    private readonly IServiceProvider _serviceProvider;
    private readonly EventProcessingOptions? _eventOptions;
    private Exception? _orderingError;
    private bool _orderingValidated;

    internal TransactionHandlerMiddleware(
        TransactionPolicyResolver resolver,
        TransactionalMessagingOptions options,
        IMessageContextAccessor contextAccessor,
        IServiceProvider serviceProvider,
        EventProcessingOptions? eventOptions = null)
    {
        _resolver = Check.Null(resolver);
        _options = Check.Null(options);
        _contextAccessor = Check.Null(contextAccessor);
        _serviceProvider = Check.Null(serviceProvider);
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

        var active = context.GetActiveTransaction();
        var policy = _resolver.ResolveHandlerPolicy(handlerType, mode, handlerMethod, active);

        return await policy.MatchAsync(
            RightAsync: async resolved =>
            {
                var result = await ExecuteAsync(resolved, messageHandler, message, context, active, next, cancellationToken);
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
                active?.MarkRollbackOnly(exception);
                return Either<Exception, object>.Left(exception);
            });
    }

    private async Task<Either<Exception, object>> ExecuteAsync(
        ResolvedTransactionPolicy policy,
        IMessageHandler handler,
        IMessage message,
        IMessageContext context,
        ITransactionBoundary? active,
        Func<Task<Either<Exception, object>>> next,
        CancellationToken cancellationToken)
    {
        // An isolated (parallel) handler scope never sees a parent transaction and must not be scoped twice.
        var needsChildScope = active is not null && !context.IsIsolatedHandlerScope();

        switch (policy.Propagation)
        {
            case TransactionPropagation.Required or TransactionPropagation.Supports when active is not null:
                return await TransactionBoundaryRunner.JoinAsync(active, next);

            case TransactionPropagation.Required:
                return await TransactionBoundaryRunner.RunInNewTransactionAsync(context.ServiceProvider, policy, context, next, cancellationToken);

            case TransactionPropagation.RequiresNew when needsChildScope:
                return await RunIsolatedAsync(handler, message, context, cancellationToken, (scopeProvider, childContext, continuation)
                    => TransactionBoundaryRunner.RunInNewTransactionAsync(scopeProvider, policy, childContext, continuation, cancellationToken));

            case TransactionPropagation.RequiresNew:
                return await TransactionBoundaryRunner.RunInNewTransactionAsync(context.ServiceProvider, policy, context, next, cancellationToken);

            case TransactionPropagation.Suppress when needsChildScope:
                return await RunIsolatedAsync(handler, message, context, cancellationToken, (_, _, continuation) => continuation());

            default:
                return await next();
        }
    }

    private async Task<Either<Exception, object>> RunIsolatedAsync(
        IMessageHandler handler,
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

            var executor = scope.ServiceProvider.GetRequiredService<IMessageHandlerPipelineExecutor>();
            return await boundary(
                scope.ServiceProvider,
                childContext,
                () => executor.ExecuteAsync(handler, message, childContext, MessageProcessingHandlerStage.Transaction, cancellationToken));
        }
        catch (Exception exception)
        {
            return exception;
        }
    }

    private bool HasExplicitPolicy(Type handlerType, System.Reflection.MethodInfo? handlerMethod)
        => _options.TryGetHandlerRule(handlerType, out _) || TransactionalMetadata.Get(handlerType, handlerMethod) is not null;

    private Exception? ValidateOrdering()
    {
        if (!_orderingValidated)
        {
            _orderingError = TransactionBoundaryRunner.ValidateInboxOrdering(
                _serviceProvider.GetServices<MessageProcessingHandlerMiddlewareConfig>(),
                typeof(TransactionHandlerMiddleware),
                "handler-level");
            _orderingValidated = true;
        }

        return _orderingError;
    }
}
