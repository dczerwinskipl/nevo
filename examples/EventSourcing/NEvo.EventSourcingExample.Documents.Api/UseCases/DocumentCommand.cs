using NEvo.Ddd.EventSourcing;
using NEvo.EventSourcingExample.Documents.Api.Domain;
using NEvo.Messaging.Cqrs.Commands;

namespace NEvo.EventSourcingExample.Documents.Api.UseCases;

/// <summary>What every command on a document shares: the document it is about, whose stream the framework loads.</summary>
public record DocumentCommand(Guid DocumentId) : Command, IAggregateCommand<Document, Guid>
{
    public Guid StreamId => DocumentId;
}
