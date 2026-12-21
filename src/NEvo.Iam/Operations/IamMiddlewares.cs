using Microsoft.Extensions.DependencyInjection;
using NEvo.Core;
using NEvo.EntityFramework.Transactions;
using NEvo.Iam.Outcomes;
using NEvo.Messaging;
using NEvo.Messaging.Context;
using NEvo.Messaging.Handling;
using NEvo.Messaging.Handling.Middleware;

namespace NEvo.Iam.Operations;

/// <summary>
/// Handler stage 150 (IAM handlers only): allocates the logical entry before enforcement (200), the handler transaction (300)
/// and the handler inbox (400), and stores the operation's own result: <c>Duplicate</c> when the handler inbox returned
/// <c>Right</c> without invoking the handler.
/// </summary>
internal sealed class IamOperationEntryMiddleware(IamRuntime runtime) : IMessageProcessingHandlerMiddleware
{
    public const int Order = MessageProcessingHandlerStage.Observability + 50;

    private static readonly AsyncLocal<IamOperationEntry?> Pending = new();

    private readonly IamRuntime _runtime = Check.Null(runtime);

    /// <summary>The entry allocated by stage 150 for the handler invocation in flight.</summary>
    internal static IamOperationEntry? PendingEntry => Pending.Value;

    public async Task<Either<Exception, object>> ExecuteAsync(
        IMessageHandler messageHandler, IMessage message, IMessageContext context, Func<Task<Either<Exception, object>>> next, CancellationToken cancellationToken)
    {
        IamBoundaryNode? owned = null;
        if (IamOutcomeCollector.Position is null)
            owned = IamOutcomeCollector.EnterBoundary(out _);

        var operation = _runtime.Handlers.OperationFor(messageHandler.HandlerDescription.HandlerType) ?? message.GetType().Name;
        var entry = _runtime.Allocate(operation, context.ServiceProvider, context, message);
        Pending.Value = entry;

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

        if (owned is not null)
            await _runtime.FinishOwnerAsync(owned, error);

        return result;
    }
}

/// <summary>
/// Handler stage 460 (IAM handlers only): inside the handler inbox (400) and the guard (450), outside resilience (500). Runs only
/// for an actual invocation: marks the entry <c>Invoked</c>, captures the coordinator transaction and opens the execution scope.
/// </summary>
internal sealed class IamOperationExecutionMiddleware(IamRuntime runtime) : IMessageProcessingHandlerMiddleware
{
    public const int Order = MessageProcessingHandlerStage.Inbox + 60;

    private readonly IamRuntime _runtime = Check.Null(runtime);

    public async Task<Either<Exception, object>> ExecuteAsync(
        IMessageHandler messageHandler, IMessage message, IMessageContext context, Func<Task<Either<Exception, object>>> next, CancellationToken cancellationToken)
    {
        if (IamOperationEntryMiddleware.PendingEntry is not { Invoked: false } entry)
            return await next();

        IamDbContext iamContext;
        IEfTransactionCoordinator coordinator;
        try
        {
            coordinator = context.ServiceProvider.GetRequiredService<IEfTransactionCoordinator>();
            entry.MarkInvoked(coordinator.CurrentTransaction);
            iamContext = context.ServiceProvider.GetRequiredService<IamDbContext>();
        }
        catch (Exception exception)
        {
            return exception;
        }

        return await _runtime.ExecuteScopeAsync(entry, iamContext, next, cancellationToken);
    }
}

/// <summary>
/// Message stage 350 (<c>Authorization + 50</c>): pushes a message-boundary node; the first instance on an empty stack owns the
/// outcome tree and, after the whole boundary completed (retries, commit or rollback), classifies it and writes the failure
/// records. The caller always receives the original result.
/// </summary>
internal sealed class IamOperationOutcomeMiddleware(IamRuntime runtime) : IMessageProcessingMiddleware
{
    public const int Order = MessageProcessingStage.Authorization + 50;

    private readonly IamRuntime _runtime = Check.Null(runtime);

    public async Task<Either<Exception, object>> ExecuteAsync(
        IMessage message, IMessageContext context, Func<Task<Either<Exception, object>>> next, CancellationToken cancellationToken)
    {
        var boundary = IamOutcomeCollector.EnterBoundary(out var owner);

        Either<Exception, object> result;
        try
        {
            result = await next();
        }
        catch (Exception exception)
        {
            result = exception;
        }

        if (owner)
            await _runtime.FinishOwnerAsync(boundary, result.LeftOrNull());

        return result;
    }
}

/// <summary>
/// Message stage 410: inside <c>TransactionRetry</c> (400), outside the message transaction (500). Each execution starts a new
/// attempt of the innermost message boundary; only attempts of the same boundary supersede each other.
/// </summary>
internal sealed class IamAttemptMiddleware : IMessageProcessingMiddleware
{
    public const int Order = MessageProcessingStage.TransactionRetry + 10;

    public async Task<Either<Exception, object>> ExecuteAsync(
        IMessage message, IMessageContext context, Func<Task<Either<Exception, object>>> next, CancellationToken cancellationToken)
    {
        IamOutcomeCollector.StartAttempt();
        return await next();
    }
}

/// <summary>
/// Message stage 510, just inside the message transaction (500): stores the coordinator transaction of this attempt
/// (or none) on the attempt node.
/// </summary>
internal sealed class IamAttemptTransactionMiddleware : IMessageProcessingMiddleware
{
    public const int Order = MessageProcessingStage.Transaction + 10;

    public async Task<Either<Exception, object>> ExecuteAsync(
        IMessage message, IMessageContext context, Func<Task<Either<Exception, object>>> next, CancellationToken cancellationToken)
    {
        if (IamOutcomeCollector.CurrentAttempt() is { } attempt)
            attempt.BoundaryTransaction = context.ServiceProvider.GetService<IEfTransactionCoordinator>()?.CurrentTransaction;

        return await next();
    }
}
