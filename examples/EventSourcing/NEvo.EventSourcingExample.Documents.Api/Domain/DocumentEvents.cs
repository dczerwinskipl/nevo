using NEvo.Ddd.EventSourcing;

namespace NEvo.EventSourcingExample.Documents.Api.Domain;

/// <summary>
/// A domain event of the document: a plain type, private to this service. What others have to know is an integration
/// event, made by <c>Integration/DocumentIntegrationEvents</c>.
/// </summary>
public abstract record DocumentDomainEvent(Guid DocumentId) : IAggregateEvent<Document, Guid>
{
    public Guid StreamId => DocumentId;
}

/// <summary>A document was created.</summary>
public record DocumentCreated(Guid DocumentId, string Data) : DocumentDomainEvent(DocumentId);

/// <summary>A document's data was changed.</summary>
public record DocumentChanged(Guid DocumentId, string Data) : DocumentDomainEvent(DocumentId);

/// <summary>A document was approved, recording the approver's identifier.</summary>
public record DocumentApproved(Guid DocumentId, string ApprovedBy) : DocumentDomainEvent(DocumentId);
