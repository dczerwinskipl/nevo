using Microsoft.Extensions.DependencyInjection;
using NEvo.Messaging.Context;

namespace NEvo.Messaging.Transactions;

/// <summary>Marker registered by <c>AddTransactionalMessaging()</c>; its presence means transactional messaging is wired.</summary>
internal sealed class TransactionalMessagingMarker;

/// <summary>Shared transaction boundary mechanics of the message-level and handler-level transaction middleware.</summary>
internal static class TransactionBoundaryRunner
{
    /// <summary>
    /// Opens a new transaction through the <see cref="ITransactionProvider"/> of <paramref name="serviceProvider"/>, attaches
    /// it to <paramref name="context"/> while <paramref name="body"/> runs and enforces strict AbortOnly: a <c>Right</c>
    /// result of a transaction already marked rollback-only becomes <see cref="TransactionAbortedException"/>.
    /// </summary>
    public static async Task<Either<Exception, object>> RunInNewTransactionAsync(
        IServiceProvider serviceProvider,
        ResolvedTransactionPolicy policy,
        IMessageContext context,
        Func<Task<Either<Exception, object>>> body,
        CancellationToken cancellationToken)
    {
        if (serviceProvider.GetService<ITransactionProvider>() is not { } provider)
        {
            return new TransactionConfigurationException(
                $"Transaction propagation {policy.Propagation} requires a transaction, but no {nameof(ITransactionProvider)} is registered.");
        }

        var feature = context.GetFeature<TransactionExecutionContext>();
        ITransactionBoundary? attempt = null;
        try
        {
            var result = await provider.ExecuteInTransactionAsync(
                new TransactionOptions(policy.IsolationLevel, policy.StoreKey, policy.RetryMode),
                async (boundary, _) =>
                {
                    attempt = boundary;
                    var previous = feature.CurrentTransaction;
                    feature.Attach(boundary);
                    try
                    {
                        return Complete(boundary, await body());
                    }
                    catch (Exception exception)
                    {
                        boundary.MarkRollbackOnly(exception);
                        return exception;
                    }
                    finally
                    {
                        if (previous is null)
                        {
                            feature.Detach();
                        }
                        else
                        {
                            feature.Attach(previous);
                        }
                    }
                },
                cancellationToken);
            // Only the provider knows the final outcome, after the action has returned.
            feature.CompletionState = attempt?.State;
            return result;
        }
        catch (Exception exception)
        {
            return exception;
        }
    }

    /// <summary>Participates in an already active transaction; a <c>Left</c> result marks it rollback-only.</summary>
    public static async Task<Either<Exception, object>> JoinAsync(ITransactionBoundary active, Func<Task<Either<Exception, object>>> body)
    {
        var result = await body();
        result.IfLeft(exception =>
        {
            // Isolated-only failures of sequential event handlers do not doom the shared transaction.
            if (!IsIsolatedOnlyFailure(exception))
            {
                active.MarkRollbackOnly(exception);
            }
        });
        return result;
    }

    private static bool IsIsolatedOnlyFailure(Exception exception)
        => exception is AggregateException { InnerExceptions.Count: > 0 } aggregate
           && aggregate.InnerExceptions.All(e => e is IsolatedHandlerException);

    /// <summary>
    /// <see cref="InboxOptions.RequireTransaction"/> guard: every inbox middleware that requires a transaction must be ordered
    /// strictly inside (after) the transaction middleware of the same pipeline.
    /// </summary>
    public static Exception? ValidateInboxOrdering<TInput>(
        IEnumerable<NEvo.Core.MiddlewareConfig<TInput, Either<Exception, object>>> configs,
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

    private static Either<Exception, object> Complete(ITransactionBoundary boundary, Either<Exception, object> result)
        => result.Match(
            Right: value => boundary.IsRollbackOnly
                ? Either<Exception, object>.Left(new TransactionAbortedException(
                    boundary.TransactionId,
                    "The transaction was marked rollback-only by a nested failure and cannot be committed.",
                    boundary.RollbackReason))
                : Either<Exception, object>.Right(value),
            Left: exception =>
            {
                boundary.MarkRollbackOnly(exception);
                return Either<Exception, object>.Left(exception);
            });
}
