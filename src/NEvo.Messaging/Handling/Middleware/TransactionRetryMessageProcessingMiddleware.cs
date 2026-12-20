using System.Data.Common;
using Microsoft.Extensions.DependencyInjection;
using NEvo.Core;
using NEvo.Messaging.Context;
using NEvo.Messaging.Transactions;

namespace NEvo.Messaging.Handling.Middleware;

/// <summary>Replays an opted-in message boundary only after a confirmed transient rollback.</summary>
public sealed class TransactionRetryMessageProcessingMiddleware : IMessageProcessingMiddleware
{
    private readonly TransactionMessageProcessingMiddleware _transaction;
    private readonly IMessageContextAccessor _accessor;
    private readonly TransactionRetryOptions _options;

    internal TransactionRetryMessageProcessingMiddleware(
        TransactionMessageProcessingMiddleware transaction,
        IMessageContextAccessor accessor,
        TransactionalMessagingOptions options)
    {
        _transaction = Check.Null(transaction);
        _accessor = Check.Null(accessor);
        _options = Check.Null(options).Retry;
    }

    public async Task<Either<Exception, object>> ExecuteAsync(IMessage message, IMessageContext context,
        Func<Task<Either<Exception, object>>> next, CancellationToken cancellationToken)
    {
        var feature = context.GetFeature<TransactionExecutionContext>();
        var active = feature.CurrentTransaction;
        var resolution = _transaction.ResolvePolicy(message, active, out var parallel);
        if (resolution.IsLeft)
        {
            var error = resolution.Match(Right: _ => null!, Left: e => e);
            active?.MarkRollbackOnly(error);
            return error;
        }

        var policy = resolution.Match(Right: p => p, Left: e => throw e);
        var ownsTransaction = policy.Propagation == TransactionPropagation.RequiresNew
            || (active is null && policy.Propagation == TransactionPropagation.Required);
        if (!ownsTransaction || policy.RetryMode != TransactionRetryMode.Enabled)
        {
            var previous = feature.PendingPolicy;
            feature.PendingPolicy = (message, policy, parallel);
            try
            {
                return await next();
            }
            finally
            {
                feature.PendingPolicy = previous;
            }
        }

        try
        {
            for (var retries = 0; ; retries++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                await using (var scope = context.ServiceProvider.CreateAsyncScope())
                {
                    var child = context.CreateChildContext(scope.ServiceProvider);
                    using var binding = _accessor.BeginScope(child);
                    var attempt = child.GetFeature<TransactionExecutionContext>();
                    attempt.PendingPolicy = (message, policy, parallel);
                    var executor = scope.ServiceProvider.GetRequiredService<IMessagePipelineExecutor>();
                    var result = await executor.ExecuteAsync(message, child, MessageProcessingStage.TransactionRetry, cancellationToken);
                    if (result.IsRight || retries >= _options.MaxRetryAttempts
                        || attempt.CompletionState != TransactionCompletionState.RolledBack
                        || !result.Match(Right: _ => false, Left: error => IsTransient(error, scope.ServiceProvider)))
                    {
                        return result;
                    }
                }

                var delay = Math.Min(_options.MaxDelay.TotalMilliseconds, _options.BaseDelay.TotalMilliseconds * Math.Pow(2, retries));
                if (_options.UseJitter)
                {
                    delay *= Random.Shared.NextDouble();
                }
                await Task.Delay(TimeSpan.FromMilliseconds(delay), cancellationToken);
            }
        }
        catch (Exception exception)
        {
            return exception;
        }
    }

    private bool IsTransient(Exception error, IServiceProvider services)
    {
        for (var cause = error; cause is not null; cause = cause.InnerException)
        {
            if (cause is OperationCanceledException or TransactionGuaranteeException or TransactionConfigurationException
                or TransactionCommitOutcomeUncertainException or DuplicateMessageProcessingException or TransactionAbortedException
                or InvalidOperationException or System.ComponentModel.DataAnnotations.ValidationException)
            {
                return false;
            }
        }

        const TransactionCompletionState state = TransactionCompletionState.RolledBack;
        return error is TimeoutException or DbException { IsTransient: true }
            || services.GetRequiredService<ITransactionProvider>().IsTransientFailure(error, state)
            || _options.ShouldRetry?.Invoke(error, state) == true;
    }
}
