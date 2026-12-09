using LanguageExt;
using NEvo.Core;
using NEvo.Messaging.Context;
using NEvo.Messaging.EntityFramework.Models;

namespace NEvo.Messaging.EntityFramework;

public class EntityFrameworkMessageInbox(IInboxDbContext dbContext) : IMessageInbox
{
    private readonly IInboxDbContext _dbContext = Check.Null(dbContext);

    public async Task<Either<Exception, bool>> IsAlreadyProcessedAsync(IMessage message, IMessageContext context, CancellationToken cancellationToken = default)
    {
        try
        {
            var messageId = message.Id;
            return await _dbContext.InboxProcessedMessages.AnyAsync(ipm => ipm.MessageId == messageId, cancellationToken);
        }
        catch (Exception ex)
        {
            return ex;
        }
    }

    public async Task<Either<Exception, bool>> IsAlreadyProcessedAsync(IMessageHandler handler, IMessage message, IMessageContext context, CancellationToken cancellationToken = default)
    {
        try
        {
            var messageId = message.Id;
            var handlerKey = handler.HandlerDescription.Key;
            return await _dbContext.InboxProcessedHandlers.AnyAsync(ipm => ipm.MessageId == messageId && ipm.HandlerKey == handlerKey, cancellationToken);
        }
        catch (Exception ex)
        {
            return ex;
        }
    }

    public async Task<Either<Exception, Unit>> RegisterProcessedAsync(IMessage message, IMessageContext context, CancellationToken cancellationToken = default)
    {
        try
        {
            await _dbContext.InboxProcessedMessages.AddAsync(new InboxProcessedMessage(message.Id, DateTime.UtcNow), cancellationToken);
            await _dbContext.SaveChangesAsync(cancellationToken);
            return Unit.Default;
        }
        catch (Exception ex)
        {
            return ex;
        }
    }

    public async Task<Either<Exception, Unit>> RegisterProcessedAsync(IMessageHandler handler, IMessage message, IMessageContext context, CancellationToken cancellationToken = default)
    {
        try
        {
            await _dbContext.InboxProcessedHandlers.AddAsync(new InboxProcessedHandler(message.Id, handler.HandlerDescription.Key, DateTime.UtcNow), cancellationToken);
            await _dbContext.SaveChangesAsync(cancellationToken);
            return Unit.Default;
        }
        catch (Exception ex)
        {
            return ex;
        }
    }
}
