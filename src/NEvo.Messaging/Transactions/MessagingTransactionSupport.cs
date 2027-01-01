using Microsoft.Extensions.DependencyInjection;
using NEvo.Core;
using NEvo.Messaging.Context;
using NEvo.Messaging.Handling;
using NEvo.Messaging.Operations;
using NEvo.Transactions.Engine;

namespace NEvo.Messaging.Transactions;

/// <summary>Marker registered by <c>AddTransactionalMessaging()</c>; its presence means transactional messaging is wired.</summary>
internal sealed class TransactionalMessagingMarker;

/// <summary>
/// The policy stage 400 resolved for a message, handed to stage 500 of the same context so it is not resolved twice.
/// Never inherited by child contexts.
/// </summary>
internal sealed class PendingTransactionPolicy : INonInheritableMessageContextFeature
{
    public (IMessage Message, TransactionPolicy Policy, bool Parallel)? Value { get; set; }
}

/// <summary>
/// Messaging execution host of the transaction engine: runs the rest of the message (or handler) pipeline in place, or in a
/// fresh DI scope with a child message context bound to <see cref="IMessageContextAccessor"/> (isolation and retry attempts).
/// </summary>
internal sealed class MessagingExecutionHost : ExecutionHost<object>
{
    private readonly IMessageContext _context;
    private readonly Func<Task<Either<Exception, object>>>? _next;
    private readonly Func<IServiceProvider, IMessageContext, CancellationToken, Task<Either<Exception, object>>> _continueIn;
    private readonly IMessageContextAccessor _accessor;
    private readonly Action<IMessageContext>? _prepareChild;
    private readonly Guid? _outerTransactionId;

    private MessagingExecutionHost(
        IMessageContext context,
        Func<Task<Either<Exception, object>>>? next,
        Func<IServiceProvider, IMessageContext, CancellationToken, Task<Either<Exception, object>>> continueIn,
        IMessageContextAccessor accessor,
        Action<IMessageContext>? prepareChild,
        Guid? outerTransactionId = null)
    {
        _context = Check.Null(context);
        _next = next;
        _continueIn = continueIn;
        _accessor = Check.Null(accessor);
        _prepareChild = prepareChild;
        _outerTransactionId = outerTransactionId;
    }

    /// <summary>A message-level host continuing the pipeline after <paramref name="stage"/> in a fresh scope.</summary>
    public static MessagingExecutionHost ForMessage(
        IMessage message,
        IMessageContext context,
        Func<Task<Either<Exception, object>>> next,
        int stage,
        IMessageContextAccessor accessor,
        Action<IMessageContext>? prepareChild = null,
        Guid? outerTransactionId = null)
        => new(context, next,
            (services, child, ct) => services.GetRequiredService<IMessagePipelineExecutor>().ExecuteAsync(message, child, stage, ct),
            accessor, prepareChild, outerTransactionId);

    /// <summary>A handler-level host continuing the handler pipeline after the transaction stage in a fresh scope.</summary>
    public static MessagingExecutionHost ForHandler(
        IMessageHandler handler,
        IMessage message,
        IMessageContext context,
        Func<Task<Either<Exception, object>>> next,
        IMessageContextAccessor accessor,
        Guid? outerTransactionId = null)
        => new(context, next,
            (services, child, ct) => services.GetRequiredService<IMessageHandlerPipelineExecutor>()
                .ExecuteAsync(handler, message, child, MessageProcessingHandlerStage.Transaction, ct),
            accessor, prepareChild: null, outerTransactionId);

    public override IServiceProvider Services => _context.ServiceProvider;

    public override async Task<Either<Exception, object>> RunAsync(CancellationToken cancellationToken)
    {
        var currentId = TransactionEngine.FindActiveIn(_context.ServiceProvider)?.Boundary.TransactionId;
        var openedByMessage = currentId is { } id && id != _outerTransactionId;
        if (!openedByMessage)
        {
            return await (_next is not null ? _next() : _continueIn(_context.ServiceProvider, _context, cancellationToken));
        }

        var previous = _context.GetFeature<MessageOwnedTransactionFeature>();
        _context.SetFeature(new MessageOwnedTransactionFeature { TransactionId = currentId!.Value });
        try
        {
            return await (_next is not null ? _next() : _continueIn(_context.ServiceProvider, _context, cancellationToken));
        }
        finally
        {
            _context.SetFeature(previous);
        }
    }

    public override async Task<Either<Exception, object>> RunInNewScopeAsync(
        Func<ExecutionHost<object>, Task<Either<Exception, object>>> body,
        CancellationToken cancellationToken)
    {
        await using var scope = _context.ServiceProvider.CreateAsyncScope();
        var childContext = _context.CreateChildContext(scope.ServiceProvider);
        _prepareChild?.Invoke(childContext);
        using var binding = _accessor.BeginScope(childContext);

        return await body(new MessagingExecutionHost(childContext, next: null, _continueIn, _accessor, _prepareChild, _outerTransactionId));
    }
}

/// <summary>
/// Binds a child message context to the DI scope a direct unit (<see cref="ITransactionalExecutor"/>) runs in, when the ambient
/// context belongs to another scope (a fresh scope for <c>RequiresNew</c>, <c>Suppress</c> or a retry attempt). Messages the unit
/// dispatches then resolve their handlers in that scope and join the unit's transaction instead of the caller's. Headers and
/// inheritable features are kept; disposing the binding restores the parent context.
/// </summary>
internal sealed class MessageContextScopeBinder(IMessageContextAccessor accessor) : IAmbientScopeBinder
{
    public IDisposable? Bind(IServiceProvider services)
    {
        var current = accessor.MessageContext;
        if (current is null || IsSameScope(current.ServiceProvider, services))
        {
            return null;
        }

        return accessor.BeginScope(current.CreateChildContext(services));
    }

    private static bool IsSameScope(IServiceProvider? contextServices, IServiceProvider services)
    {
        if (ReferenceEquals(contextServices, services))
        {
            return true;
        }

        var token = TransactionEngine.TokenOf(services);
        return token is not null && ReferenceEquals(token, TransactionEngine.TokenOf(contextServices));
    }
}

/// <summary>Message-specific rules of the transaction middlewares.</summary>
internal static class MessagingTransactionSupport
{
    /// <summary>Isolated-only failures of sequential event handlers do not doom a joined shared transaction.</summary>
    public static bool IsIsolatedOnlyFailure(Exception exception)
        => exception is AggregateException { InnerExceptions.Count: > 0 } aggregate
           && aggregate.InnerExceptions.All(e => e is IsolatedHandlerException);

    /// <summary>
    /// <see cref="InboxOptions.RequireTransaction"/> guard: every inbox middleware that requires a transaction must be ordered
    /// strictly inside (after) the transaction middleware of the same pipeline.
    /// </summary>
    public static Exception? ValidateInboxOrdering<TInput>(
        IEnumerable<MiddlewareConfig<TInput, Either<Exception, object>>> configs,
        Type transactionMiddlewareType,
        string pipelineName)
    {
        var all = configs.ToArray();
        var transactionOrders = all.Where(c => c.Middleware.GetType() == transactionMiddlewareType).Select(c => c.Order).ToArray();
        if (transactionOrders.Length == 0)
        {
            return null;
        }

        var transactionOrder = transactionOrders.Max();
        var misplaced = all.FirstOrDefault(c =>
            c.Middleware is Handling.Middleware.InboxMessageProcessingMiddleware { Options.RequireTransaction: true }
            && c.Order <= transactionOrder);

        return misplaced is null
            ? null
            : new TransactionConfigurationException(
                $"The {pipelineName} inbox middleware (order {misplaced.Order}) runs outside the transaction middleware (order {transactionOrder}). "
                + $"Order it after the transaction stage or set {nameof(InboxOptions)}.{nameof(InboxOptions.RequireTransaction)} = false.");
    }
}

public static class MessageContextExtensions
{
    /// <summary>
    /// Returns a view of the ambient transaction for the DI scope of <paramref name="context"/> (the same view as the injectable
    /// <see cref="ITransactionContext"/>). Never null; <see cref="ITransactionContext.IsActive"/> is false when no transaction
    /// of this scope is active.
    /// </summary>
    public static ITransactionContext GetTransactionContext(this IMessageContext context)
        => new ScopedTransactionContext(Check.Null(context).ServiceProvider);

    /// <summary>
    /// The active transaction visible to <paramref name="context"/>, or null. Tolerates contexts without a service provider
    /// (e.g. test doubles), so callers on the non-transactional path never fail.
    /// </summary>
    internal static ITransactionBoundary? GetActiveTransaction(this IMessageContext context)
        => TransactionEngine.GetActiveTransaction(context.ServiceProvider);
}
