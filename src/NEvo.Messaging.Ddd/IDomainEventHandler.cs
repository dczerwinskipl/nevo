using NEvo.Ddd;
using NEvo.Messaging.Context;

namespace NEvo.Messaging.Ddd;

/// <summary>Reacts to a domain event of its own bounded context, in the transaction of the command. Several are allowed.</summary>
public interface IDomainEventHandler<in TEvent> where TEvent : IDomainEvent
{
    /// <summary>Handles the event. A <c>Left</c> stops the dispatch and rolls the transaction back.</summary>
    Task<Either<Exception, Unit>> HandleAsync(TEvent domainEvent, IMessageContext context, CancellationToken cancellationToken);
}
