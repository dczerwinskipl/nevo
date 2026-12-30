namespace NEvo.Transactions.Extensibility;

/// <summary>
/// Says whether a transaction may commit. Register any number as scoped services. A validator only reads and answers: it changes no
/// data, sends nothing and calls no other system, because work it adds is neither checked nor taken back.
/// </summary>
public interface ITransactionValidator
{
    /// <summary>
    /// Runs after open changes are saved, before the commit. An error rolls back this local transaction and becomes the result of
    /// the operation.
    /// </summary>
    Task<Either<Exception, Unit>> ValidateAsync(ITransactionBoundary transaction, CancellationToken cancellationToken);

    /// <summary>
    /// The local transaction is about to roll back: forget what this object remembers about it. This is no place to undo what other
    /// systems did; that needs a compensating message or a process of its own. Not called when the commit itself fails.
    /// </summary>
    void Abandon(ITransactionBoundary transaction) { }
}
