using Microsoft.Extensions.DependencyInjection;
using NEvo.Core;
using NEvo.Transactions;
using NEvo.Transactions.Extensibility;

namespace NEvo.Audit.Internal;

/// <summary>
/// <see cref="IAuditedExecutor"/>: allocates the entry, then delegates the transaction, propagation and retry decisions to
/// <see cref="ITransactionalExecutor"/> (no transaction logic of its own). The entry is attached to the execution scope the
/// executor opened for the work, so the lifecycle observer classifies it from the outcome tree.
/// </summary>
internal sealed class AuditedExecutor(IServiceProvider services, AuditRuntime runtime) : IAuditedExecutor
{
    private readonly IServiceProvider _services = Check.Null(services);
    private readonly AuditRuntime _runtime = Check.Null(runtime);

    public Task<Either<Exception, T>> ExecuteAsync<T>(
        string operation, Func<CancellationToken, Task<Either<Exception, T>>> work, CancellationToken cancellationToken = default)
        => ExecuteAsync(operation, TransactionPolicy.Required, work, cancellationToken);

    public Task<Either<Exception, T>> ExecuteAsync<T>(
        string operation, TransactionPolicy policy, Func<CancellationToken, Task<Either<Exception, T>>> work, CancellationToken cancellationToken = default)
    {
        Validate(operation, policy, work);
        return RunAsync<T>(
            operation,
            policy,
            (executor, wrapped, token) => executor.ExecuteAsync<T>(policy, token2 => wrapped(_services, token2), token),
            (_, token) => work(token),
            cancellationToken);
    }

    public Task<Either<Exception, T>> ExecuteAsync<TService, T>(
        string operation, Func<TService, CancellationToken, Task<Either<Exception, T>>> work, CancellationToken cancellationToken = default)
        where TService : notnull
        => ExecuteAsync(operation, TransactionPolicy.Required, work, cancellationToken);

    public Task<Either<Exception, T>> ExecuteAsync<TService, T>(
        string operation, TransactionPolicy policy, Func<TService, CancellationToken, Task<Either<Exception, T>>> work, CancellationToken cancellationToken = default)
        where TService : notnull
    {
        Validate(operation, policy, work);
        return RunAsync<T>(
            operation,
            policy,
            (executor, wrapped, token) => executor.ExecuteAsync<IServiceProvider, T>(policy, (inner, token2) => wrapped(inner, token2), token),
            (inner, token) => work(inner.GetRequiredService<TService>(), token),
            cancellationToken);
    }

    private static void Validate(string operation, TransactionPolicy policy, Delegate work)
    {
        Check.NullOrEmpty(operation);
        Check.Null(policy);
        Check.Null(work);
        if (policy.Propagation is not (TransactionPropagation.Required or TransactionPropagation.RequiresNew))
        {
            throw new ArgumentException(
                $"An audited operation needs a transaction on its log's store: propagation {policy.Propagation} is not allowed; use Required or RequiresNew.",
                nameof(policy));
        }
    }

    private async Task<Either<Exception, T>> RunAsync<T>(
        string operation,
        TransactionPolicy policy,
        Func<ITransactionalExecutor, Func<IServiceProvider, CancellationToken, Task<Either<Exception, T>>>, CancellationToken, Task<Either<Exception, T>>> execute,
        Func<IServiceProvider, CancellationToken, Task<Either<Exception, T>>> body,
        CancellationToken cancellationToken)
    {
        var storeKey = _runtime.EffectiveStoreKey(policy.StoreKey);
        if (_runtime.Stores.Find(storeKey) is null)
        {
            return new AuditConfigurationException(
                $"Store '{AuditRuntime.DisplayKey(storeKey)}' has no audit log; audited operation '{operation}' did not run.");
        }

        var accessor = _services.GetRequiredService<IExecutionScopeAccessor>();
        Either<Exception, T> result;
        var attached = false;
        try
        {
            result = await execute(
                _services.GetRequiredService<ITransactionalExecutor>(),
                async (inner, token) =>
                {
                    // One entry per execution: a retried attempt allocates its own, the replaced one is discarded.
                    var entry = _runtime.Allocate(operation, storeKey, accessor, inner);
                    entry.IsExecutorCall = true;
                    var isAttached = ExecutionScopeEntries<AuditOperationEntry>.Attach(accessor, entry);
                    attached |= isAttached;
                    if (!isAttached)
                    {
                        return new AuditConfigurationException("The audited operation has no execution scope.");
                    }

                    var scopeResult = await _runtime.ExecuteScopeAsync(entry, inner, () => body(inner, token), token);

                    // Completed before the root finishes: the observer classifies after the outermost commit or rollback.
                    entry.Complete(scopeResult.LeftOrNull(), duplicate: false, _runtime.Now);
                    return scopeResult;
                },
                cancellationToken);
        }
        catch (Exception exception)
        {
            result = exception;
        }

        // The executor refused or failed before the work ran in any attempt. With an enclosing execution scope the refusal joins
        // that tree and is classified once the root completed; only a call without any enclosing scope is recorded directly.
        if (!attached && result.IsLeft)
        {
            var entry = _runtime.Allocate(operation, storeKey, accessor, _services);
            entry.Complete(result.LeftOrNull(), duplicate: false, _runtime.Now);
            if (!ExecutionScopeEntries<AuditOperationEntry>.Attach(accessor, entry))
            {
                await _runtime.RecordUnattachedAsync(entry, result.LeftOrNull());
            }
        }

        return result;
    }
}
