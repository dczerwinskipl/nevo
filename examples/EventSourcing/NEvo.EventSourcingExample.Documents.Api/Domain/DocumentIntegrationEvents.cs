using NEvo.Ddd;
using NEvo.Messaging.Ddd;
using NEvo.Messaging.Events;

namespace NEvo.EventSourcingExample.Documents.Api.Domain;

/// <summary>The integration event for other services: a document was approved.</summary>
public sealed record DocumentWasApproved(Guid DocumentId) : Event;

/// <summary>Decides what of a document becomes public. A domain event it does not map stays private.</summary>
public sealed class DocumentEventMapper : IIntegrationEventMapper<Document>
{
    public IEnumerable<Event> Map(IReadOnlyList<IDomainEvent> raised)
        => raised.OfType<DocumentApproved>().Select(approved => new DocumentWasApproved(approved.DocumentId));
}
