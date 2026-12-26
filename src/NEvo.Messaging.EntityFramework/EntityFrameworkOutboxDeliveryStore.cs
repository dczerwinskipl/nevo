using LanguageExt;
using Microsoft.Extensions.Logging;
using NEvo.Core;
using NEvo.EntityFramework.Transactions;
using NEvo.Messaging.EntityFramework.Models;
using NEvo.Messaging.EntityFramework.Transactions;
using NEvo.Messaging.Outbox;
using NEvo.Messaging.Transporting;
using Status = NEvo.Messaging.EntityFramework.Models.OutboxMessage.OutboxMessageStatus;

namespace NEvo.Messaging.EntityFramework;

/// <summary>
/// EF Core storage of the outbox delivery. Every call joins the active EF transaction of the scope, as
/// <see cref="EntityFrameworkMessageOutbox"/> does. A row is taken and settled with a conditional update, so that of several
/// workers only one gets it.
/// </summary>
internal sealed class EntityFrameworkOutboxDeliveryStore(
    IOutboxDbContext dbContext,
    IEfTransactionCoordinator? transactionCoordinator = null,
    TimeProvider? timeProvider = null,
    ILogger<EntityFrameworkOutboxDeliveryStore>? logger = null) : IOutboxDeliveryStore
{
    private readonly IOutboxDbContext _dbContext = Check.Null(dbContext);
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    private DateTime UtcNow => _timeProvider.GetUtcNow().UtcDateTime;

    public Task<Either<Exception, Unit>> SaveAsync(MessageEnvelopeDto message, IReadOnlyCollection<string> receivers, CancellationToken cancellationToken = default)
    {
        Check.Null(message);
        Check.Null(receivers);
        return ParticipateAsync(async transaction =>
        {
            var headers = OutboxHeaders.Serialize(message.Headers);
            foreach (var receiver in receivers.Distinct(StringComparer.Ordinal))
            {
                var row = new OutboxMessage(message.MessageId, message.Payload, message.MessageType, headers, message.PartitionKey, 0) { Receiver = receiver };
                await _dbContext.OutboxMessages.AddAsync(row, cancellationToken);
            }

            // Inside an active transaction the rows stay staged: the next checkpoint flushes them with the business writes.
            if (transaction is null)
            {
                await _dbContext.SaveChangesAsync(cancellationToken);
            }

            return Unit.Default;
        });
    }

    public Task<Either<Exception, IReadOnlyList<OutboxDelivery>>> LeaseAsync(
        IReadOnlyCollection<string> receivers, int count, TimeSpan duration, CancellationToken cancellationToken = default)
    {
        Check.Null(receivers);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(count);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(duration, TimeSpan.Zero);
        var names = receivers.ToList();

        return ParticipateAsync<IReadOnlyList<OutboxDelivery>>(async transaction =>
        {
            var candidates = await Takeable(names, UtcNow)
                .AsNoTracking()
                .OrderBy(m => m.Deferrals)
                .ThenBy(m => m.Order)
                .ThenBy(m => m.MessageId)
                .Take(count)
                .ToListAsync(cancellationToken);

            var deliveries = new List<OutboxDelivery>(candidates.Count);
            try
            {
                foreach (var row in candidates)
                {
                    if (await TakeAsync(row, duration, cancellationToken) is { } delivery)
                    {
                        deliveries.Add(delivery);
                    }
                }
            }
            // Outside a transaction every taken row is already committed: a Left would leave leases that nobody knows.
            catch (Exception exception) when (transaction is null && _dbContext.Database.CurrentTransaction is null && deliveries.Count > 0)
            {
                logger?.LogWarning(exception, "Taking outbox rows failed after {Count} of them, which are returned.", deliveries.Count);
            }

            return deliveries;
        });
    }

    /// <returns>The delivery, or null when another worker has the row or it cannot be read.</returns>
    private async Task<OutboxDelivery?> TakeAsync(OutboxMessage row, TimeSpan duration, CancellationToken cancellationToken)
    {
        var leaseId = Guid.NewGuid();
        var now = UtcNow;
        var until = now + duration;

        // Another worker may have had the row since it was read: it has to be free still, and as it was read.
        var taken = await Row(row.MessageId, row.Receiver)
            .Where(m => m.Status == Status.Created
                        && m.Attempts == row.Attempts && m.Deferrals == row.Deferrals
                        && (m.NextAttemptAt == null || m.NextAttemptAt <= now)
                        && (m.LeasedUntil == null || m.LeasedUntil <= now))
            .ExecuteUpdateAsync(update => update
                .SetProperty(m => m.LeaseId, leaseId)
                .SetProperty(m => m.LeasedUntil, until), cancellationToken);
        if (taken == 0)
        {
            return null;
        }

        var headers = OutboxHeaders.Deserialize(row.Headers);
        if (headers.IsLeft)
        {
            var error = headers.Match(Right: _ => string.Empty, Left: ex => $"{ex.Message} {ex.InnerException?.Message}".TrimEnd());
            await Held(row.MessageId, row.Receiver, leaseId).ExecuteUpdateAsync(update => update
                .SetProperty(m => m.Status, Status.Failed)
                .SetProperty(m => m.NextAttemptAt, (DateTime?)null)
                .SetProperty(m => m.LastError, error)
                .SetProperty(m => m.LeaseId, (Guid?)null)
                .SetProperty(m => m.LeasedUntil, (DateTime?)null), cancellationToken);
            return null;
        }

        return headers.Match<OutboxDelivery?>(
            Right: h => new OutboxDelivery(
                new MessageEnvelopeDto(row.MessageId, row.MessageType, row.Payload, h, row.PartitionKey),
                row.Receiver, row.Attempts, row.Deferrals, leaseId, until),
            Left: _ => null);
    }

    public Task<Either<Exception, bool>> CompleteAsync(OutboxDelivery delivery, CancellationToken cancellationToken = default)
    {
        Check.Null(delivery);
        return SettleAsync(delivery, held => held.ExecuteUpdateAsync(update => update
            .SetProperty(m => m.Status, Status.Published)
            .SetProperty(m => m.NextAttemptAt, (DateTime?)null)
            .SetProperty(m => m.LastError, (string?)null)
            .SetProperty(m => m.LeaseId, (Guid?)null)
            .SetProperty(m => m.LeasedUntil, (DateTime?)null), cancellationToken));
    }

    public Task<Either<Exception, bool>> ReleaseAsync(OutboxDelivery delivery, CancellationToken cancellationToken = default)
    {
        Check.Null(delivery);
        return SettleAsync(delivery, held => held.ExecuteUpdateAsync(update => update
            .SetProperty(m => m.LeaseId, (Guid?)null)
            .SetProperty(m => m.LeasedUntil, (DateTime?)null), cancellationToken));
    }

    public Task<Either<Exception, bool>> DeferAsync(OutboxDelivery delivery, string error, DateTime retryAt, CancellationToken cancellationToken = default)
    {
        Check.Null(delivery);
        Check.Null(error);
        return SettleAsync(delivery, held => held.ExecuteUpdateAsync(update => update
            .SetProperty(m => m.Deferrals, m => m.Deferrals + 1)
            .SetProperty(m => m.NextAttemptAt, retryAt)
            .SetProperty(m => m.LastError, error)
            .SetProperty(m => m.LeaseId, (Guid?)null)
            .SetProperty(m => m.LeasedUntil, (DateTime?)null), cancellationToken));
    }

    public Task<Either<Exception, bool>> FailAsync(OutboxDelivery delivery, string error, DateTime? retryAt, CancellationToken cancellationToken = default)
    {
        Check.Null(delivery);
        Check.Null(error);
        var status = retryAt is null ? Status.Failed : Status.Created;
        return SettleAsync(delivery, held => held.ExecuteUpdateAsync(update => update
            .SetProperty(m => m.Status, status)
            .SetProperty(m => m.Attempts, m => m.Attempts + 1)
            .SetProperty(m => m.NextAttemptAt, retryAt)
            .SetProperty(m => m.LastError, error)
            .SetProperty(m => m.LeaseId, (Guid?)null)
            .SetProperty(m => m.LeasedUntil, (DateTime?)null), cancellationToken));
    }

    public Task<Either<Exception, IReadOnlyList<UndeliveredEvent>>> GetUndeliveredAsync(
        int count, string? receiver = null, string? key = null, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(count);

        return ParticipateAsync<IReadOnlyList<UndeliveredEvent>>(async _ =>
        {
            var messages = _dbContext.OutboxMessages;
            var query = messages.AsNoTracking().Where(m => m.Status == Status.Created || m.Status == Status.Failed);
            if (receiver is not null)
            {
                query = query.Where(m => m.Receiver == receiver);
            }

            if (key is not null)
            {
                query = query.Where(m => m.PartitionKey == key);
            }

            var rows = await query
                .OrderBy(m => m.Status != Status.Failed)
                .ThenBy(m => m.LastError == null)
                .ThenBy(m => m.Order)
                .ThenBy(m => m.MessageId)
                .Take(count)
                .Select(m => new
                {
                    m.MessageId,
                    m.MessageType,
                    m.Receiver,
                    m.PartitionKey,
                    m.Status,
                    m.Attempts,
                    m.Deferrals,
                    m.NextAttemptAt,
                    m.LastError,
                    Behind = messages.Count(other => m.PartitionKey != null
                        && other.Receiver == m.Receiver && other.PartitionKey == m.PartitionKey
                        && (other.Status == Status.Created || other.Status == Status.Failed)
                        && (other.Order > m.Order || (other.Order == m.Order && other.MessageId.CompareTo(m.MessageId) > 0)))
                })
                .ToListAsync(cancellationToken);

            return rows.ConvertAll(m => new UndeliveredEvent(
                m.MessageId, m.MessageType, m.Receiver, m.PartitionKey,
                m.Status == Status.Failed ? OutboxDeliveryStatus.SetAside : OutboxDeliveryStatus.Waiting,
                m.Attempts, m.Deferrals,
                m.NextAttemptAt is { } next ? DateTime.SpecifyKind(next, DateTimeKind.Utc) : null,
                m.LastError, m.Behind));
        });
    }

    public Task<Either<Exception, bool>> RetryAsync(Guid messageId, string receiver, CancellationToken cancellationToken = default)
    {
        Check.Null(receiver);
        return ParticipateAsync(async _ => await Idle(messageId, receiver).ExecuteUpdateAsync(update => update
            .SetProperty(m => m.Status, Status.Created)
            .SetProperty(m => m.Attempts, 0)
            .SetProperty(m => m.Deferrals, 0)
            .SetProperty(m => m.NextAttemptAt, (DateTime?)null)
            .SetProperty(m => m.LeaseId, (Guid?)null)
            .SetProperty(m => m.LeasedUntil, (DateTime?)null), cancellationToken) > 0);
    }

    public Task<Either<Exception, bool>> DiscardAsync(Guid messageId, string receiver, CancellationToken cancellationToken = default)
    {
        Check.Null(receiver);
        return ParticipateAsync(async _ => await Idle(messageId, receiver).ExecuteUpdateAsync(update => update
            .SetProperty(m => m.Status, Status.Discarded)
            .SetProperty(m => m.NextAttemptAt, (DateTime?)null)
            .SetProperty(m => m.LeaseId, (Guid?)null)
            .SetProperty(m => m.LeasedUntil, (DateTime?)null), cancellationToken) > 0);
    }

    /// <summary>
    /// The waiting rows that are due and free. A row with a key has to be the first undelivered one of its key and receiver, and no
    /// other of them may be taken: a row that was committed late can be earlier than one a worker already has.
    /// </summary>
    private IQueryable<OutboxMessage> Takeable(List<string> receivers, DateTime now)
    {
        var messages = _dbContext.OutboxMessages;
        return messages.Where(m => receivers.Contains(m.Receiver)
            && m.Status == Status.Created
            && (m.NextAttemptAt == null || m.NextAttemptAt <= now)
            && (m.LeasedUntil == null || m.LeasedUntil <= now)
            && (m.PartitionKey == null || !messages.Any(other =>
                other.Receiver == m.Receiver && other.PartitionKey == m.PartitionKey && other.MessageId != m.MessageId
                // The status first, so that the delivered rows of a key are not read. A taken row is always a waiting one.
                && (other.Status == Status.Created || other.Status == Status.Failed)
                && (other.LeasedUntil > now || other.Order < m.Order || (other.Order == m.Order && other.MessageId.CompareTo(m.MessageId) < 0)))));
    }

    private IQueryable<OutboxMessage> Row(Guid messageId, string receiver) =>
        _dbContext.OutboxMessages.Where(m => m.MessageId == messageId && m.Receiver == receiver);

    private IQueryable<OutboxMessage> Held(Guid messageId, string receiver, Guid leaseId) =>
        Row(messageId, receiver).Where(m => m.LeaseId == leaseId && m.Status == Status.Created);

    /// <summary>The undelivered row, unless a worker has it right now.</summary>
    private IQueryable<OutboxMessage> Idle(Guid messageId, string receiver)
    {
        var now = UtcNow;
        return Row(messageId, receiver).Where(m => (m.Status == Status.Created || m.Status == Status.Failed)
            && (m.LeasedUntil == null || m.LeasedUntil <= now));
    }

    /// <summary>Changes the row only while it still has the lease of the delivery: also an ended one that nobody took over.</summary>
    private Task<Either<Exception, bool>> SettleAsync(OutboxDelivery delivery, Func<IQueryable<OutboxMessage>, Task<int>> settle) =>
        ParticipateAsync(async _ => await settle(Held(delivery.Message.MessageId, delivery.Receiver, delivery.LeaseId)) > 0);

    /// <summary>Runs <paramref name="action"/> in the active transaction, if any, and turns its failure into a <c>Left</c>.</summary>
    private Task<Either<Exception, T>> ParticipateAsync<T>(Func<IEfTransaction?, Task<T>> action) =>
        EfTransactionParticipation.EnsureEnlisted(transactionCoordinator, _dbContext)
            .Match(
                Right: transaction => RunAsync(action, transaction.ToNullable()),
                Left: ex => Task.FromResult(Either<Exception, T>.Left(ex)));

    private static async Task<Either<Exception, T>> RunAsync<T>(Func<IEfTransaction?, Task<T>> action, IEfTransaction? transaction)
    {
        try
        {
            return await action(transaction);
        }
        catch (Exception ex)
        {
            return EfTransactionParticipation.Fail(transaction, ex);
        }
    }
}
