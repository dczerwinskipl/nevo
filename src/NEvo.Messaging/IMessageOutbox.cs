using NEvo.Messaging.Transporting;

namespace NEvo.Messaging;

/// <summary>Stores messages to be published to an external transport.</summary>
public interface IMessageOutbox
{
    Task<Either<Exception, IReadOnlyList<MessageEnvelopeDto>>> GetMessagesToPublishAsync(int count, int? partition = null, CancellationToken cancellationToken = default);

    Task<Either<Exception, Unit>> SaveMessageAsync(MessageEnvelopeDto message, CancellationToken cancellationToken = default);
}
