namespace NEvo.Iam;

/// <summary>
/// Unit of audit (architecture §7b). Allocates a logical entry (fresh <c>OperationId</c>, captured actor and correlation
/// metadata), then opens an execution scope inside the caller's coordinator transaction on
/// <see cref="IamPersistence.StoreKey"/>, or in a new one when none is active. Every security-managed change made while the
/// scope is innermost is attributed to it; on <c>Right</c> the scope is flushed and needs at least one success record with
/// its own <c>OperationId</c>, otherwise the result is <c>Left(IamAuditMissingException)</c>. The final outcome is
/// classified by the owning boundary and failures are written by <see cref="IIamFailureAuditWriter"/>.
/// </summary>
public interface IIamOperations
{
    Task<Either<Exception, TResult>> RunAsync<TResult>(
        string operation,
        Func<IamOperationContext, CancellationToken, Task<Either<Exception, TResult>>> body,
        CancellationToken cancellationToken);
}

/// <summary>The identity of the IAM operation an execution scope belongs to.</summary>
public sealed class IamOperationContext
{
    internal IamOperationContext(Guid operationId, Guid? parentOperationId, string operation)
    {
        OperationId = operationId;
        ParentOperationId = parentOperationId;
        Operation = operation;
    }

    public Guid OperationId { get; }

    public Guid? ParentOperationId { get; }

    public string Operation { get; }
}
