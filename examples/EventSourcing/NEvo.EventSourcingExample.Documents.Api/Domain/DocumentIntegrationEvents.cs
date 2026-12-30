using Microsoft.Extensions.DependencyInjection;
using NEvo.Messaging.Events;

namespace NEvo.EventSourcingExample.Documents.Api.Domain;

/// <summary>The integration event for other services: a document was approved.</summary>
public sealed record DocumentWasApproved(Guid DocumentId) : Event;

/// <summary>What other services hear of a document.</summary>
internal static class DocumentIntegrationEvents
{
    // Others may rely on an approved document only, so a draft and its changes are not announced.
    public static IServiceCollection AddDocumentIntegrationEvents(this IServiceCollection services) => services
        .AddIntegrationEventMapping<Document, DocumentApproved, DocumentWasApproved>(e => new(e.DocumentId));
}
