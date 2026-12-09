using LanguageExt;
using System.Text.Json;
using NEvo.Core;
using NEvo.Messaging.Context;
using NEvo.Messaging.EntityFramework.Models;
using NEvo.Messaging.Transporting;

namespace NEvo.Messaging.EntityFramework;

public class EntityFrameworkMessageOutbox(IOutboxDbContext dbContext) : IMessageOutbox
{
    private readonly IOutboxDbContext _dbContext = Check.Null(dbContext);

    public async Task<Either<Exception, IReadOnlyList<MessageEnvelopeDto>>> GetMessagesToPublishAsync(int count, int? partition = null, CancellationToken cancellationToken = default)
    {
        try
        {
            IQueryable<OutboxMessage> query = _dbContext.OutboxMessages
                .AsNoTracking()
                .Where(m => m.Status == OutboxMessage.OutboxMessageStatus.Created);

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
                    return headers.Map(_ => (IReadOnlyList<MessageEnvelopeDto>)result);
                }

                headers.IfRight(h => result.Add(new MessageEnvelopeDto(row.MessageId, row.MessageType, row.Payload, h, row.PartitionKey)));
            }

            return result;
        }
        catch (Exception ex)
        {
            return ex;
        }
    }

    public async Task<Either<Exception, Unit>> SaveMessageAsync(MessageEnvelopeDto message, CancellationToken cancellationToken = default)
    {
        try
        {
            var headers = JsonSerializer.Serialize<IDictionary<string, string>>(message.Headers ?? new MessageContextHeaders());

            //TODO partitioning
            await _dbContext.OutboxMessages.AddAsync(new OutboxMessage(message.MessageId, message.Payload, message.MessageType, headers, message.PartitionKey, 0), cancellationToken);
            await _dbContext.SaveChangesAsync(cancellationToken);
            return Unit.Default;
        }
        catch (Exception ex)
        {
            return ex;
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
