using LanguageExt;
using NEvo.Ddd;
using NEvo.Ddd.EventSourcing;
using NEvo.Authorization;
using NEvo.EventSourcingExample.Documents.Api.UseCases;

namespace NEvo.EventSourcingExample.Documents.Api.Domain;

/// <summary>
/// A document aggregate root. Its concrete runtime type reflects the document's current
/// lifecycle state: <see cref="EditableDocument"/> before approval, <see
/// cref="ApprovedDocument"/> after.
/// </summary>
/// <remarks>
/// The methods take the command, and <c>Approve</c> the identity of the caller, which is the convention of
/// <c>NEvo.Ddd.EventSourcing</c>. It is the one exception to the rule that a domain takes nothing from messaging or
/// authorization.
/// </remarks>
public abstract class Document(Guid id, string data) : IAggregateRoot<Guid>
{
    public Guid Id { get; } = id;
    public string Data { get; } = data;

    /// <summary>Decides document creation by emitting a <see cref="DocumentCreated"/> event.</summary>
    public static Either<Exception, IEnumerable<DocumentDomainEvent>> Create(CreateDocument command)
    {
        return new[] { new DocumentCreated(command.DocumentId, command.Data) };
    }

    /// <summary>Applies <see cref="DocumentCreated"/>, producing the document's initial state.</summary>
    public static Document Apply(DocumentCreated @event)
    {
        return new EditableDocument(@event.DocumentId, @event.Data);
    }
}

/// <summary>A document that has not yet been approved and can still be changed.</summary>
public sealed class EditableDocument(Guid id, string data) : Document(id, data)
{
    /// <summary>Decides a document data change by emitting a <see cref="DocumentChanged"/> event.</summary>
    public Either<Exception, IEnumerable<DocumentDomainEvent>> Change(ChangeDocument command)
    {
        return new[] { new DocumentChanged(Id, command.Data) };
    }

    /// <summary>Approves an editable document by emitting a <see cref="DocumentApproved"/> event.</summary>
    /// <remarks>
    /// <see cref="DocumentApproved.ApprovedBy"/> is the key of the resolved <see cref="ICurrentIdentity"/>'s
    /// effective principal — resolved per-invocation through the aggregate-method convention's parameter
    /// injection. Declaring <see cref="ICurrentIdentity"/> here means this decision requires an identity: the
    /// framework resolves one or does not invoke this method at all.
    /// </remarks>
    public Either<Exception, IEnumerable<DocumentDomainEvent>> Approve(ApproveDocument command, ICurrentIdentity currentIdentity)
        => new[] { new DocumentApproved(Id, ApprovedBy: currentIdentity.Identity.Effective.ToKey()) };

    /// <summary>Applies <see cref="DocumentChanged"/>, returning the updated state.</summary>
    public EditableDocument Apply(DocumentChanged @event)
        => new(Id, @event.Data);

    /// <summary>Applies <see cref="DocumentApproved"/>, transitioning to <see cref="ApprovedDocument"/>.</summary>
    public ApprovedDocument Apply(DocumentApproved @event)
        => new(Id, Data, @event.ApprovedBy);
}

/// <summary>A document that has been approved.</summary>
public sealed class ApprovedDocument(Guid id, string data, string approvedBy) : Document(id, data)
{
    public string ApprovedBy { get; } = approvedBy;
}
