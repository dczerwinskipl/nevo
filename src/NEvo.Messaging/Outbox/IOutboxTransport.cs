using NEvo.Messaging.Transporting;

namespace NEvo.Messaging.Outbox;

/// <summary>The way to one receiver. NEvo.Messaging.Web brings REST; an application can add a broker.</summary>
public interface IOutboxTransport
{
    /// <summary>The name events are routed to with <see cref="OutboxDeliveryOptions.Route"/>.</summary>
    string Receiver { get; }

    /// <summary>
    /// Sends one stored event. It is resolved from a new scope for every message, with a message context of that message. The
    /// token is cancelled when the lease of the row ends and when the host stops.
    /// </summary>
    /// <returns>
    /// <c>Left(<see cref="MessageReceiverUnavailableException"/>)</c>: the event is deferred, which is not counted. Any other
    /// <c>Left</c> counts as an attempt.
    /// </returns>
    Task<Either<Exception, Unit>> SendAsync(MessageEnvelopeDto message, CancellationToken cancellationToken);
}
