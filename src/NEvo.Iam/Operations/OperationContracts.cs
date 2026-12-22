using NEvo.Transactions;

namespace NEvo.Iam;

/// <summary>
/// Unit of audit (architecture §7b): a thin wrapper over <see cref="ITransactionalExecutor"/> with no transaction logic of its
/// own. Allocates a logical entry (fresh <c>OperationId</c>, captured actor and correlation metadata) on the current execution
/// scope, runs <paramref name="body"/> through the executor on <see cref="IamPersistence.StoreKey"/> (default
/// <see cref="TransactionPolicy.Required"/>; interactive flows pass <see cref="TransactionPolicy.RequiresNew"/>) and opens an
/// execution scope inside it. Every security-managed change made while the scope is innermost is attributed to it; on
/// <c>Right</c> the scope is flushed and needs at least one success record with its own <c>OperationId</c>, otherwise the
/// result is <c>Left(IamAuditMissingException)</c>. The final outcome is classified once per root by the lifecycle observer
/// and failures are written by <see cref="IIamFailureAuditWriter"/>.
/// </summary>
public interface IIamOperations
{
    /// <param name="operation">The operation name recorded in the audit.</param>
    /// <param name="body">The work; it receives the identity of the operation and the DI scope the engine chose.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <param name="policy">
    /// Transaction policy; the store key is always <see cref="IamPersistence.StoreKey"/> (another store key is rejected).
    /// Null means <see cref="TransactionPolicy.Required"/>.
    /// </param>
    Task<Either<Exception, TResult>> RunAsync<TResult>(
        string operation,
        Func<IamOperationContext, CancellationToken, Task<Either<Exception, TResult>>> body,
        CancellationToken cancellationToken,
        TransactionPolicy? policy = null);
}

/// <summary>The identity of the IAM operation an execution scope belongs to.</summary>
public sealed class IamOperationContext
{
    internal IamOperationContext(Guid operationId, Guid? parentOperationId, string operation, IServiceProvider services)
    {
        OperationId = operationId;
        ParentOperationId = parentOperationId;
        Operation = operation;
        Services = services;
    }

    public Guid OperationId { get; }

    public Guid? ParentOperationId { get; }

    public string Operation { get; }

    /// <summary>The DI scope the engine chose (the caller's, an isolated scope or an attempt scope).</summary>
    public IServiceProvider Services { get; }
}
