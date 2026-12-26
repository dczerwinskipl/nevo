using NEvo.Messaging.Transporting;

namespace NEvo.Messaging.Outbox;

/// <summary>The storage side. Separate from <see cref="IMessageOutbox"/>, so existing implementations of that interface still compile.</summary>
/// <remarks>A row is <i>undelivered</i> while it waits or is set aside.</remarks>
public interface IOutboxDeliveryStore
{
    /// <summary>Stores one row per receiver in the active transaction.</summary>
    Task<Either<Exception, Unit>> SaveAsync(MessageEnvelopeDto message, IReadOnlyCollection<string> receivers, CancellationToken cancellationToken = default);

    /// <summary>
    /// Takes the first undelivered event of each key and receiver, those with the fewest deferrals first, then in order. A row that
    /// cannot be read is set aside and does not stop the others. Outside a transaction, a failure after the first taken row returns
    /// the rows taken so far, so that no lease is lost.
    /// </summary>
    Task<Either<Exception, IReadOnlyList<OutboxDelivery>>> LeaseAsync(IReadOnlyCollection<string> receivers, int count, TimeSpan duration, CancellationToken cancellationToken = default);

    /// <summary>The event has arrived.</summary>
    /// <returns><c>Right(false)</c>: the lease has ended and the row belongs to another worker.</returns>
    Task<Either<Exception, bool>> CompleteAsync(OutboxDelivery delivery, CancellationToken cancellationToken = default);

    /// <summary>The event was not tried; the row is as before.</summary>
    /// <returns><c>Right(false)</c>: the lease has ended and the row belongs to another worker.</returns>
    Task<Either<Exception, bool>> ReleaseAsync(OutboxDelivery delivery, CancellationToken cancellationToken = default);

    /// <summary>The event was tried, which is not counted as an attempt. <paramref name="retryAt"/> is in UTC.</summary>
    /// <returns><c>Right(false)</c>: the lease has ended and the row belongs to another worker.</returns>
    Task<Either<Exception, bool>> DeferAsync(OutboxDelivery delivery, string error, DateTime retryAt, CancellationToken cancellationToken = default);

    /// <summary>Counts an attempt. <paramref name="retryAt"/> is in UTC; <see langword="null"/> sets the row aside.</summary>
    /// <returns><c>Right(false)</c>: the lease has ended and the row belongs to another worker.</returns>
    Task<Either<Exception, bool>> FailAsync(OutboxDelivery delivery, string error, DateTime? retryAt, CancellationToken cancellationToken = default);

    /// <summary>For an operator: the undelivered rows, those set aside first, then those with an error, then in order.</summary>
    Task<Either<Exception, IReadOnlyList<UndeliveredEvent>>> GetUndeliveredAsync(int count, string? receiver = null, string? key = null, CancellationToken cancellationToken = default);

    /// <summary>For an operator: lets an undelivered row, set aside or still waiting, be taken at once, with its counters at zero.</summary>
    /// <returns><c>Right(false)</c>: no such row, or a worker has it right now.</returns>
    Task<Either<Exception, bool>> RetryAsync(Guid messageId, string receiver, CancellationToken cancellationToken = default);

    /// <summary>For an operator: gives an undelivered row up, so it no longer holds back the later ones.</summary>
    /// <returns><c>Right(false)</c>: no such row, or a worker has it right now.</returns>
    Task<Either<Exception, bool>> DiscardAsync(Guid messageId, string receiver, CancellationToken cancellationToken = default);
}
