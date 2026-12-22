namespace NEvo.Transactions;

/// <summary>
/// Runs a unit of work under the same engine, semantics and defaults as a transactional message handler, without
/// <c>IMessageContext</c> and without Messaging. <c>Right</c> commits (after the checkpoint flush) when the call owns the
/// transaction; <c>Left</c> rolls back, or marks a joined transaction rollback-only; a thrown exception becomes <c>Left</c>.
/// </summary>
/// <remarks>
/// Choice rule: write a closure for "do this atomically here"; use the service-resolved form when the work needs its own
/// transaction (<see cref="TransactionPropagation.RequiresNew"/>, <see cref="TransactionPropagation.Suppress"/>) or retries.
/// </remarks>
public interface ITransactionalExecutor
{
    /// <summary>
    /// Closure: a transactional block in the caller's DI scope with the default policy (<see cref="TransactionPolicy.Required"/>
    /// plus the store and isolation defaults). Never retried. Joins only a transaction owned by the same DI scope; joining one
    /// of another DI scope returns <c>Left(TransactionGuaranteeException)</c>.
    /// </summary>
    Task<Either<Exception, T>> ExecuteAsync<T>(
        Func<CancellationToken, Task<Either<Exception, T>>> work, CancellationToken cancellationToken = default);

    /// <summary>
    /// Closure with an explicit policy: propagation <see cref="TransactionPropagation.Required"/> or
    /// <see cref="TransactionPropagation.Supports"/>, retry <see cref="TransactionRetryMode.Default"/> or
    /// <see cref="TransactionRetryMode.Disabled"/> only.
    /// </summary>
    /// <exception cref="ArgumentException">
    /// The policy asks for <see cref="TransactionPropagation.RequiresNew"/>, <see cref="TransactionPropagation.Suppress"/> or
    /// <see cref="TransactionRetryMode.Enabled"/>; thrown at the call, before any work, in every context.
    /// </exception>
    Task<Either<Exception, T>> ExecuteAsync<T>(TransactionPolicy policy,
        Func<CancellationToken, Task<Either<Exception, T>>> work, CancellationToken cancellationToken = default);

    /// <summary>
    /// Service-resolved: a re-executable unit, like a handler. <typeparamref name="TService"/> is resolved from the scope the
    /// engine chose (the owner's scope when joining or opening in place, an isolated scope, or a fresh scope per retry attempt).
    /// Default policy; the global retry default applies. <c>TService = IServiceProvider</c> gives the scope itself.
    /// </summary>
    Task<Either<Exception, T>> ExecuteAsync<TService, T>(
        Func<TService, CancellationToken, Task<Either<Exception, T>>> work, CancellationToken cancellationToken = default)
        where TService : notnull;

    /// <summary>Service-resolved with an explicit policy; every propagation and retry mode is allowed.</summary>
    Task<Either<Exception, T>> ExecuteAsync<TService, T>(TransactionPolicy policy,
        Func<TService, CancellationToken, Task<Either<Exception, T>>> work, CancellationToken cancellationToken = default)
        where TService : notnull;
}
