using NEvo.Messaging.Context;
using NEvo.Messaging.Handling;

namespace NEvo.Messaging;

/// <summary>Tracks processed messages (and message/handler pairs) so redelivered messages are not processed twice.</summary>
public interface IMessageInbox
{
    Task<Either<Exception, bool>> IsAlreadyProcessedAsync(IMessage message, IMessageContext context, CancellationToken cancellationToken = default);

    Task<Either<Exception, bool>> IsAlreadyProcessedAsync(IMessageHandler handler, IMessage message, IMessageContext context, CancellationToken cancellationToken = default);

    Task<Either<Exception, Unit>> RegisterProcessedAsync(IMessage message, IMessageContext context, CancellationToken cancellationToken = default);

    Task<Either<Exception, Unit>> RegisterProcessedAsync(IMessageHandler handler, IMessage message, IMessageContext context, CancellationToken cancellationToken = default);
}
