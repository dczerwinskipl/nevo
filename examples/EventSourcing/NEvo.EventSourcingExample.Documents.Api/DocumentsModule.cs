using Microsoft.Extensions.DependencyInjection;
using NEvo.EventSourcingExample.Documents.Api.Integration;
using NEvo.EventSourcingExample.Documents.Api.UseCases;
using NEvo.Messaging.Handling;

namespace NEvo.EventSourcingExample.Documents.Api;

public static class DocumentsModule
{
    /// <summary>Registers the handlers of Documents and what it announces to others.</summary>
    public static IServiceCollection AddDocuments(this IServiceCollection services)
    {
        services.AddDocumentIntegrationEvents();
        return services.Configure<MessageHandlerExtractorConfiguration>(options =>
        {
            options.Handlers.Add(typeof(GetDocumentQueryHandler));
        });
    }
}
