using Microsoft.Extensions.DependencyInjection;
using NEvo.Core;
using NEvo.Iam.Outcomes;
using NEvo.Messaging.Context;
using NEvo.Transactions;
using NEvo.Transactions.Extensibility;

namespace NEvo.Iam.Operations;

/// <summary>
/// <see cref="IIamOperations"/>: allocates the entry, then delegates the transaction, propagation and retry decisions to
/// <see cref="ITransactionalExecutor"/>. The entry is attached to the execution scope the executor opened for the work, so the
/// lifecycle observer classifies it from the outcome tree.
/// </summary>
internal sealed class IamOperations(IServiceProvider services, IamRuntime runtime) : IIamOperations
{
    private readonly IServiceProvider _services = Check.Null(services);
    private readonly IamRuntime _runtime = Check.Null(runtime);

    public async Task<Either<Exception, TResult>> RunAsync<TResult>(
        string operation,
        Func<IamOperationContext, CancellationToken, Task<Either<Exception, TResult>>> body,
        CancellationToken cancellationToken,
        TransactionPolicy? policy = null)
    {
        Check.NullOrEmpty(operation);
        Check.Null(body);

        var accessor = _services.GetRequiredService<IExecutionScopeAccessor>();
        Either<Exception, TResult> result;
        var attached = false;
        try
        {
            if (policy?.StoreKey is { } key && !string.Equals(key, IamPersistence.StoreKey, StringComparison.Ordinal))
            {
                result = new IamTransactionGuaranteeException(
                    $"IAM operation '{operation}' runs only on store '{IamPersistence.StoreKey}', not '{key}'.");
            }
            else
            {
                var effective = (policy ?? TransactionPolicy.Required) with { StoreKey = IamPersistence.StoreKey };
                result = await _services.GetRequiredService<ITransactionalExecutor>().ExecuteAsync<IServiceProvider, TResult>(
                    effective,
                    async (inner, token) =>
                    {
                        // One entry per execution: a retried attempt allocates its own, the superseded one is discarded.
                        var entry = _runtime.Allocate(operation, accessor, inner, inner.GetService<IMessageContextAccessor>()?.MessageContext, null);
                        entry.IsRunAsyncCall = true;
                        var isAttached = IamScopes.Attach(accessor, entry);
                        attached |= isAttached;
                        if (!isAttached)
                            return new IamTransactionRequiredException("The IAM operation has no execution scope.");

                        var context = inner.GetRequiredService<IamDbContext>();
                        entry.MarkInvoked(inner.GetService<ITransactionContext>()?.CurrentTransaction);
                        var scopeResult = await _runtime.ExecuteScopeAsync(entry, context, () => body(entry.ToContext(inner), token), token);

                        // Completed before the root finishes: the observer classifies after the outermost commit or rollback.
                        entry.Complete(scopeResult.LeftOrNull(), duplicate: false, _runtime.Now);
                        return scopeResult;
                    },
                    cancellationToken);
            }
        }
        catch (Exception exception)
        {
            result = exception;
        }

        // The executor refused or failed before the work ran in any attempt. (A final attempt that fails before its callback after
        // an earlier attempt ran is re-created from the tree by the observer.) With an enclosing execution scope the refusal joins that tree and is
        // classified once the root completed (after the enclosing transaction released its locks, under retry filtering); only a
        // call without any enclosing scope has no root to wait for and is recorded directly.
        if (!attached && result.IsLeft)
        {
            var entry = _runtime.Allocate(operation, accessor, _services, _services.GetService<IMessageContextAccessor>()?.MessageContext, null);
            entry.IsRunAsyncCall = true;
            entry.Complete(result.LeftOrNull(), duplicate: false, _runtime.Now);
            if (!IamScopes.Attach(accessor, entry))
                await _runtime.RecordUnattachedAsync(entry, result.LeftOrNull());
        }

        return result;
    }
}
