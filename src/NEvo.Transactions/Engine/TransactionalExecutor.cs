using NEvo.Core;
using NEvo.Transactions.Extensibility;

namespace NEvo.Transactions.Engine;

/// <summary>Scoped <see cref="ITransactionalExecutor"/>: the direct execution host of the engine.</summary>
internal sealed class TransactionalExecutor(TransactionEngine engine, IServiceProvider services) : ITransactionalExecutor
{
    private const string ClosureName = nameof(ITransactionalExecutor);

    private readonly TransactionEngine _engine = Check.Null(engine);
    private readonly IServiceProvider _services = Check.Null(services);

    public Task<Either<Exception, T>> ExecuteAsync<T>(
        Func<CancellationToken, Task<Either<Exception, T>>> work, CancellationToken cancellationToken = default)
        => ExecuteAsync(TransactionPolicy.Required, work, cancellationToken);

    public Task<Either<Exception, T>> ExecuteAsync<T>(
        TransactionPolicy policy, Func<CancellationToken, Task<Either<Exception, T>>> work, CancellationToken cancellationToken = default)
    {
        Check.Null(policy);
        Check.Null(work);

        if (policy.Propagation is TransactionPropagation.RequiresNew or TransactionPropagation.Suppress)
        {
            throw new ArgumentException(
                $"A closure runs in the caller's DI scope and cannot use {policy.Propagation}: its captured dependencies cannot be isolated. "
                + "Use ExecuteAsync<TService, T> so the engine resolves the work from an isolated scope.",
                nameof(policy));
        }

        if (policy.RetryMode == TransactionRetryMode.Enabled)
        {
            throw new ArgumentException(
                "A closure is never retried: a retry would reuse a DbContext that still tracks the failed attempt and repeat the side "
                + "effects of captured services. Use ExecuteAsync<TService, T> so every attempt gets a fresh scope.",
                nameof(policy));
        }

        return _engine.ExecuteDirectAsync(ClosureName, policy, closure: true, new ClosureExecutionHost<T>(_services, work), cancellationToken);
    }

    public Task<Either<Exception, T>> ExecuteAsync<TService, T>(
        Func<TService, CancellationToken, Task<Either<Exception, T>>> work, CancellationToken cancellationToken = default)
        where TService : notnull
        => ExecuteAsync(TransactionPolicy.Required, work, cancellationToken);

    public Task<Either<Exception, T>> ExecuteAsync<TService, T>(
        TransactionPolicy policy, Func<TService, CancellationToken, Task<Either<Exception, T>>> work, CancellationToken cancellationToken = default)
        where TService : notnull
    {
        Check.Null(policy);
        Check.Null(work);

        return _engine.ExecuteDirectAsync(
            typeof(TService).Name, policy, closure: false, new ServiceResolvedExecutionHost<TService, T>(_services, work), cancellationToken);
    }
}

/// <summary>
/// View of the ambient transaction for one DI scope: the injectable <see cref="ITransactionContext"/> and Messaging's
/// <c>context.GetTransactionContext()</c>. A transaction owned by another DI scope is not shown, because that scope's
/// coordinator never enlisted this scope's resources.
/// </summary>
internal sealed class ScopedTransactionContext(IServiceProvider? services) : ITransactionContext
{
    public ITransactionBoundary? CurrentTransaction => TransactionEngine.GetActiveTransaction(services);

    public void MarkRollbackOnly(Exception? reason = null) => CurrentTransaction?.MarkRollbackOnly(reason);
}

internal sealed class ExecutionScopeAccessor : IExecutionScopeAccessor
{
    public IExecutionScope? Current => TransactionEngine.Current;
}
