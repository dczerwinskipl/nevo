using Microsoft.Extensions.DependencyInjection;
using NEvo.Core;
using NEvo.Messaging;
using NEvo.Messaging.Context;
using NEvo.Messaging.Handling;
using NEvo.Messaging.Handling.Middleware;
using NEvo.Transactions.Extensibility;

namespace NEvo.Iam.Operations;

/// <summary>
/// Handler stage 150 (IAM handlers only): allocates the logical entry before enforcement (200), the handler transaction (300)
/// and the handler inbox (400), attaches it to the current execution scope of the transaction foundation, and stores the
/// operation's own result: <c>Duplicate</c> when the handler inbox returned <c>Right</c> without invoking the handler. The
/// outcome is classified once per root by <see cref="Outcomes.IamOutcomeObserver"/>.
/// </summary>
internal sealed class IamOperationEntryMiddleware(IamRuntime runtime, IExecutionScopeAccessor accessor) : IMessageProcessingHandlerMiddleware
{
    public const int Order = MessageProcessingHandlerStage.Observability + 50;

    private readonly IamRuntime _runtime = Check.Null(runtime);
    private readonly IExecutionScopeAccessor _accessor = Check.Null(accessor);

    public async Task<Either<Exception, object>> ExecuteAsync(
        IMessageHandler messageHandler, IMessage message, IMessageContext context, Func<Task<Either<Exception, object>>> next, CancellationToken cancellationToken)
    {
        var operation = _runtime.Handlers.OperationFor(messageHandler.HandlerDescription.HandlerType) ?? message.GetType().Name;
        var entry = _runtime.Allocate(operation, _accessor, context.ServiceProvider, context, message);
        if (!IamScopes.Attach(_accessor, entry))
        {
            // No execution scope means transactional messaging is not composed: nothing could classify or audit the outcome.
            return new IamTransactionRequiredException(
                $"IAM handler '{messageHandler.HandlerDescription.HandlerType.Name}' needs transactional messaging (AddTransactionalMessaging).");
        }

        Either<Exception, object> result;
        try
        {
            result = await next();
        }
        catch (Exception exception)
        {
            result = exception;
        }

        var error = result.LeftOrNull();
        entry.Complete(error, duplicate: error is null && !entry.Invoked, _runtime.Now);
        return result;
    }
}

/// <summary>
/// Handler stage 460 (IAM handlers only): inside the handler inbox (400) and the guard (450), outside resilience (500). Runs only
/// for an actual invocation: marks the entry <c>Invoked</c>, captures the transaction visible to the handler's DI scope and opens
/// the execution scope.
/// </summary>
internal sealed class IamOperationExecutionMiddleware(IamRuntime runtime, IExecutionScopeAccessor accessor) : IMessageProcessingHandlerMiddleware
{
    public const int Order = MessageProcessingHandlerStage.Inbox + 60;

    private readonly IamRuntime _runtime = Check.Null(runtime);
    private readonly IExecutionScopeAccessor _accessor = Check.Null(accessor);

    public async Task<Either<Exception, object>> ExecuteAsync(
        IMessageHandler messageHandler, IMessage message, IMessageContext context, Func<Task<Either<Exception, object>>> next, CancellationToken cancellationToken)
    {
        if (IamScopes.Pending(_accessor) is not { } entry)
            return await next();

        IamDbContext iamContext;
        try
        {
            entry.MarkInvoked(context.ServiceProvider.GetService<ITransactionContext>()?.CurrentTransaction);
            iamContext = context.ServiceProvider.GetRequiredService<IamDbContext>();
        }
        catch (Exception exception)
        {
            return exception;
        }

        return await _runtime.ExecuteScopeAsync(entry, iamContext, next, cancellationToken);
    }
}
