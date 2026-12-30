using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NEvo.Messaging.Context;
using NEvo.Messaging.Transactions;
using NEvo.Transactions.Extensibility;
using System.Reflection;

namespace NEvo.Messaging.Handling;

public class MessageHandlerAdapter(MessageHandlerDescription messageHandlerDescription, ILogger<MessageHandlerAdapter> logger) : IMessageHandler
{
    private readonly MethodInfo _genericInvokeHandlerAsyncMethod = typeof(MessageHandlerAdapter)
        .GetMethod(nameof(InvokeHandlerAsync), BindingFlags.NonPublic | BindingFlags.Instance)!
        .MakeGenericMethod(messageHandlerDescription.ReturnType!);

    public MessageHandlerDescription HandlerDescription { get; } = messageHandlerDescription;

    public Task<Either<Exception, object>> HandleAsync(IMessage message, IMessageContext context, CancellationToken cancellationToken)
        => (Task<Either<Exception, object>>)_genericInvokeHandlerAsyncMethod.Invoke(this, [message, context, cancellationToken])!;

    private async Task<Either<Exception, object>> InvokeHandlerAsync<TResult>(IMessage message, IMessageContext context, CancellationToken cancellationToken)
    {
        var result = await InvokeGuardedAsync<TResult>(message, context, cancellationToken);

        result = result.MapLeft(exception => TranslateConflict(exception, context));

        // Innermost boundary: a failing handler dooms the active transaction before any outer middleware sees the result.
        result.IfLeft(exception => context.GetActiveTransaction()?.MarkRollbackOnly(exception));
        return result;
    }

    // The provider knows the conflict of its store. Asked only after a failure, and never at the cost of the original error.
    private Exception TranslateConflict(Exception exception, IMessageContext context)
    {
        try
        {
            return context.ServiceProvider?.GetService<ITransactionProvider>()?.TranslateConflict(exception) ?? exception;
        }
        catch (Exception failure)
        {
            logger.LogWarning(failure, "The transaction provider could not be asked about a concurrency conflict; the error of the handler is unchanged.");
            return exception;
        }
    }

    private async Task<Either<Exception, object>> InvokeGuardedAsync<TResult>(IMessage message, IMessageContext context, CancellationToken cancellationToken)
    {
        try
        {
            if (TransactionalMetadata.RequiresTransaction(HandlerDescription.HandlerType, HandlerDescription.Method)
                && context.ServiceProvider?.GetService(typeof(TransactionalMessagingMarker)) is null)
            {
                return new TransactionConfigurationException(
                    $"Handler '{HandlerDescription.HandlerType.Name}' declares [Transactional] requiring a transaction, but transactional messaging is not registered (AddTransactionalMessaging()).");
            }

            var handler = ActivatorUtilities.CreateInstance(context.ServiceProvider, HandlerDescription.HandlerType);
            var resultTask = (Task<Either<Exception, TResult>>)HandlerDescription.Method!.Invoke(handler, [InProcessMessage.ContentOf(message), context, cancellationToken])!;
            var result = await resultTask;

            return result.Map(value => (object)value!);
        }
        catch (TargetInvocationException exc)
        {
            var innerException = exc.InnerException ?? exc;
            logger.LogError(innerException, "{Message}", innerException.Message);
            return innerException;
        }
        catch (Exception exc)
        {
            logger.LogError(exc, "{Message}", exc.Message);
            return exc;
        }
    }
}
