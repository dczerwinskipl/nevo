using NEvo.Ddd.EventSourcing;
using NEvo.Authorization;
using NEvo.EventSourcingExample.Documents.Api.Authorization;
using NEvo.Messaging.Cqrs.Commands;

namespace NEvo.EventSourcingExample.Documents.Api.Domain;

public record DocumentCommand(Guid DocumentId) : Command, IAggregateCommand<Document, Guid>
{
    public Guid StreamId => DocumentId;
}

/// <summary>Creates a new document.</summary>
public record CreateDocument(Guid DocumentId, string Data) : DocumentCommand(DocumentId);

/// <summary>Changes an existing document's data.</summary>
public record ChangeDocument(Guid DocumentId, string Data) : DocumentCommand(DocumentId);

/// <summary>
/// Requests approval of a document. Requires the <see cref="ApproveDocuments"/> permission.
/// </summary>
[RequirePermission<ApproveDocuments>]
public record ApproveDocument(Guid DocumentId) : DocumentCommand(DocumentId);
