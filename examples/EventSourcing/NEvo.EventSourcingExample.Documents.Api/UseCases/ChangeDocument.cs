namespace NEvo.EventSourcingExample.Documents.Api.UseCases;

/// <summary>Changes an existing document's data. <c>EditableDocument.Change</c> decides it.</summary>
public record ChangeDocument(Guid DocumentId, string Data) : DocumentCommand(DocumentId);
