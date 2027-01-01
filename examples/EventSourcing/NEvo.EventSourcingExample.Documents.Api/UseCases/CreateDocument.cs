namespace NEvo.EventSourcingExample.Documents.Api.UseCases;

/// <summary>Creates a new document. <c>Document.Create</c> decides it.</summary>
public record CreateDocument(Guid DocumentId, string Data) : DocumentCommand(DocumentId);
