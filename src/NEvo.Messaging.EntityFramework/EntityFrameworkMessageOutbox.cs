using LanguageExt;
using System.Text.Json;
using NEvo.Core;
using NEvo.Messaging.Context;
using NEvo.EntityFramework.Transactions;
using NEvo.Messaging.EntityFramework.Models;
using NEvo.Messaging.EntityFramework.Transactions;
using NEvo.Messaging.Transporting;

namespace NEvo.Messaging.EntityFramework;

/// <summary>
/// EF Core outbox. When an EF transaction is active in the scope, the outbox context must be enlisted in it and saved
/// messages are only staged (flushed at the next checkpoint, atomically with the business writes); otherwise they are
/// flushed immediately. Any failure inside an active transaction marks it rollback-only.
/// </summary>
public sealed class EntityFrameworkMessageOutbox(
    IOutboxDbContext dbContext,
    IEfTransactionCoordinator? transactionCoordinator = null) : IMessageOutbox
{
    private readonly IOutboxDbContext _dbContext = Check.Null(dbContext);

    public Task<Either<Exception, IReadOnlyList<MessageEnvelopeDto>>> GetMessagesToPublishAsync(int count, int? partition = null, CancellationToken cancellationToken = default) =>
        EfTransactionParticipation.EnsureEnlisted(transactionCoordinator, _dbContext)
            .Match(
                Right: transaction => GetMessagesToPublishAsync(count, partition, transaction.ToNullable(), cancellationToken),
                Left: ex => Task.FromResult(Either<Exception, IReadOnlyList<MessageEnvelopeDto>>.Left(ex)));

    public Task<Either<Exception, Unit>> SaveMessageAsync(MessageEnvelopeDto message, CancellationToken cancellationToken = default)
    {
        Check.Null(message);
        return EfTransactionParticipation.EnsureEnlisted(transactionCoordinator, _dbContext)
            .Match(
                Right: transaction => SaveMessageAsync(message, transaction.ToNullable(), cancellationToken),
                Left: ex => Task.FromResult(Either<Exception, Unit>.Left(ex)));
    }

    private async Task<Either<Exception, IReadOnlyList<MessageEnvelopeDto>>> GetMessagesToPublishAsync(
        int count, int? partition, IEfTransaction? transaction, CancellationToken cancellationToken)
    {
        try
        {
            IQueryable<OutboxMessage> query = _dbContext.OutboxMessages
                .AsNoTracking()
                // Rows with a receiver belong to the delivery of the package, not to the publisher of the application.
                .Where(m => m.Status == OutboxMessage.OutboxMessageStatus.Created && m.Receiver == string.Empty);

            if (partition.HasValue)
            {
                var partitionValue = partition.Value;
                query = query.Where(m => m.Partition == partitionValue);
            }

            //TODO: locking
            var rows = await query
                .OrderBy(m => m.Order)
                .ThenBy(m => m.MessageId)
                .Take(count)
                .ToListAsync(cancellationToken);

            var result = new List<MessageEnvelopeDto>(rows.Count);
            foreach (var row in rows)
            {
                var headers = DeserializeHeaders(row.Headers);
                if (headers.IsLeft)
                {
                    return headers
                        .MapLeft(ex => EfTransactionParticipation.Fail(transaction, ex))
                        .Map(_ => (IReadOnlyList<MessageEnvelopeDto>)result);
                }

                headers.IfRight(h => result.Add(new MessageEnvelopeDto(row.MessageId, row.MessageType, row.Payload, ReservedHeaders.Strip(h).Headers, row.PartitionKey)));
            }

            return result;
        }
        catch (Exception ex)
        {
            return EfTransactionParticipation.Fail(transaction, ex);
        }
    }

    private async Task<Either<Exception, Unit>> SaveMessageAsync(MessageEnvelopeDto message, IEfTransaction? transaction, CancellationToken cancellationToken)
    {
        try
        {
            var headers = JsonSerializer.Serialize<IDictionary<string, string>>(ReservedHeaders.Strip(message.Headers ?? new MessageContextHeaders()).Headers);

            //TODO partitioning
            await _dbContext.OutboxMessages.AddAsync(new OutboxMessage(message.MessageId, message.Payload, message.MessageType, headers, message.PartitionKey, 0), cancellationToken);
            if (transaction is null)
            {
                await _dbContext.SaveChangesAsync(cancellationToken);
            }

            // Inside an active transaction the row stays staged: the next checkpoint flushes it with the business writes.
            return Unit.Default;
        }
        catch (Exception ex)
        {
            return EfTransactionParticipation.Fail(transaction, ex);
        }
    }

    private static Either<Exception, MessageContextHeaders> DeserializeHeaders(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return new MessageContextHeaders();
        }

        try
        {
            var dictionary = JsonSerializer.Deserialize<Dictionary<string, string>>(json);
            return dictionary is null
                ? new InvalidOperationException("Outbox message headers are not a JSON object.")
                : new MessageContextHeaders(dictionary);
        }
        catch (JsonException ex)
        {
            return new InvalidOperationException("Outbox message headers are malformed.", ex);
        }
    }
}
