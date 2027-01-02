using NEvo.EventSourcingExample.Documents.Api.UseCases;

namespace NEvo.EventSourcingExample.Documents.Api;

public static class DocumentsEndpoints
{
    /// <summary>Maps the Documents example's command and query HTTP endpoints.</summary>
    /// <remarks>
    /// <c>RequireAuthorization()</c> on the approve endpoint and the <c>ApproveDocument</c>
    /// permission requirement are independent gates: the former only requires an
    /// authenticated caller; the latter is enforced separately by the message-level
    /// permission pipeline.
    /// <para>
    /// Creating, changing and reading a document ask for no sign-in on purpose: the example shows one protected operation,
    /// approving, next to anonymous ones. An application of your own would protect them too.
    /// </para>
    /// </remarks>
    public static WebApplication MapDocuments(this WebApplication app)
    {
        app.MapCommandEndpoint<CreateDocument>("/api/documents");
        app.MapCommandEndpoint<ChangeDocument>("/api/documents/change");
        app.MapCommandEndpoint<ApproveDocument>("/api/documents/approve").RequireAuthorization();
        app.MapQueryEndpoint<GetDocumentQuery, DocumentDto>("/api/documents/{documentId:guid}");
        return app;
    }
}
