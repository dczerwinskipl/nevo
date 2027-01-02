using NEvo.Authorization;
using NEvo.EventSourcingExample.Documents.Api.Authorization;

namespace NEvo.EventSourcingExample.Documents.Api.UseCases;

/// <summary>
/// Requests approval of a document. Requires the <see cref="ApproveDocuments"/> permission.
/// <c>EditableDocument.Approve</c> decides it.
/// </summary>
[RequirePermission<ApproveDocuments>]
public record ApproveDocument(Guid DocumentId) : DocumentCommand(DocumentId);
