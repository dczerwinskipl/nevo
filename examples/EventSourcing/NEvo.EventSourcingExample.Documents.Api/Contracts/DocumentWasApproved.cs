using NEvo.Messaging.Events;

namespace NEvo.EventSourcingExample.Documents.Api.Contracts;

/// <summary>The integration event for other services: a document was approved.</summary>
public sealed record DocumentWasApproved(Guid DocumentId) : Event;
