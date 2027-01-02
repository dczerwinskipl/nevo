using Microsoft.Extensions.DependencyInjection;
using NEvo.EventSourcingExample.Documents.Api.Contracts;
using NEvo.EventSourcingExample.Documents.Api.Domain;

namespace NEvo.EventSourcingExample.Documents.Api.Integration;

/// <summary>What other services hear of a document.</summary>
internal static class DocumentIntegrationEvents
{
    // Others may rely on an approved document only, so a draft and its changes are not announced.
    public static IServiceCollection AddDocumentIntegrationEvents(this IServiceCollection services) => services
        .AddIntegrationEventMapping<Document, DocumentApproved, DocumentWasApproved>(e => new(e.DocumentId));
}
