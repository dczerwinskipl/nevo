using Microsoft.Extensions.DependencyInjection;
using NEvo.Audit;
using NEvo.Audit.Internal;
using NEvo.Core;
using NEvo.Messaging.Context;
using NEvo.Messaging.Handling;
using NEvo.Messaging.Handling.Middleware;
using NEvo.Messaging.Operations;
using NEvo.Transactions.Extensibility;

namespace NEvo.Messaging.Audit;

/// <summary>
/// Handler stage 150 (audited handlers only): allocates the logical entry before enforcement (200), the handler transaction (300)
/// and the handler inbox (400), attaches it to the current execution scope of the transaction foundation and stores the
/// operation's own result: <c>Duplicate</c> when the handler inbox returned <c>Right</c> without invoking the handler. The outcome
/// is classified once per root by the audit observer.
/// </summary>
internal sealed class AuditEntryMiddleware(AuditRuntime runtime, AuditedHandlerSelector selector, IExecutionScopeAccessor accessor)
    : IMessageProcessingHandlerMiddleware
{
    public const int Order = MessageProcessingHandlerStage.Observability + 50;

    public async Task<Either<Exception, object>> ExecuteAsync(
        IMessageHandler messageHandler, IMessage message, IMessageContext context, Func<Task<Either<Exception, object>>> next, CancellationToken cancellationToken)
    {
        var active = context.ServiceProvider.GetService<ITransactionContext>()?.CurrentTransaction;
        if (selector.Select(messageHandler, message, active) is not { } audited)
        {
            return await next();
        }

        if (selector.TransactionalMessagingMissing)
        {
            return new AuditConfigurationException(
                $"Audited handler '{messageHandler.HandlerDescription.HandlerType.Name}' needs transactional messaging (AddTransactionalMessaging).");
        }

        if (runtime.Stores.Find(audited.StoreKey) is null)
        {
            return new AuditConfigurationException(
                $"Store '{AuditRuntime.DisplayKey(audited.StoreKey)}' has no audit log; audited handler '{messageHandler.HandlerDescription.HandlerType.Name}' was not entered.");
        }

        context.SetFeature(new AuditMessageFeature { MessageId = message.Id.ToString() });
        var entry = runtime.Allocate(audited.Operation, audited.StoreKey, accessor, context.ServiceProvider);
        if (!ExecutionScopeEntries<AuditOperationEntry>.Attach(accessor, entry))
        {
            // No execution scope means transactional messaging is not composed: nothing could classify or audit the outcome.
            return new AuditConfigurationException(
                $"Audited handler '{messageHandler.HandlerDescription.HandlerType.Name}' needs transactional messaging (AddTransactionalMessaging).");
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
        var replayed = context.GetFeature<OperationExecutionFeature>().Replayed;
        entry.Complete(error, duplicate: replayed || (error is null && !entry.Invoked), runtime.Now);
        return result;
    }
}

/// <summary>
/// Handler stage 460 (audited handlers only): inside the handler inbox (400) and the guard (450), outside resilience (500). Runs
/// only for an actual invocation: checks the transaction, marks the entry <c>Invoked</c> and opens the execution scope.
/// </summary>
internal sealed class AuditExecutionMiddleware(AuditRuntime runtime, IExecutionScopeAccessor accessor) : IMessageProcessingHandlerMiddleware
{
    public const int Order = MessageProcessingHandlerStage.Inbox + 60;

    public async Task<Either<Exception, object>> ExecuteAsync(
        IMessageHandler messageHandler, IMessage message, IMessageContext context, Func<Task<Either<Exception, object>>> next, CancellationToken cancellationToken)
    {
        var entry = ExecutionScopeEntries<AuditOperationEntry>.Visible(accessor).FirstOrDefault(e => !e.Invoked && !e.IsFinalized);
        return entry is null
            ? await next()
            : await runtime.ExecuteScopeAsync(entry, context.ServiceProvider, next, cancellationToken);
    }
}
