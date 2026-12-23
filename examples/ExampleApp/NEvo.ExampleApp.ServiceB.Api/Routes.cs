using NEvo.ExampleApp.ServiceB.Api.ExampleDomain;

namespace Microsoft.AspNetCore.Routing;

public static class Routes
{
    public static WebApplication MapServiceBRoutes(this WebApplication app)
    {
        // An authenticated caller (401 otherwise) whose principal holds the permission of the command (403 otherwise).
        app.MapMessagesEndpoints().RequireAuthorization();
        app.MapCommandEndpoint<ServiceBCommand>("/api/hello").RequireAuthorization();
        return app;
    }
}
