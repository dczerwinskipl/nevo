namespace NEvo.Transactions.Extensibility;

/// <summary>Asked before a transaction commits. Register any number as scoped services.</summary>
public interface ITransactionValidator
{
    /// <summary>Runs after open changes are saved. An error rolls back the transaction and becomes the operation result.</summary>
    Task<Either<Exception, Unit>> ValidateAsync(ITransactionBoundary transaction, CancellationToken cancellationToken);

    /// <summary>Forget transaction state before rollback on operation or validation failure. Commit failures do not trigger this call.</summary>
    void Abandon(ITransactionBoundary transaction) { }
}
