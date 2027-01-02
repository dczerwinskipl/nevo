using Microsoft.Extensions.FileProviders;

namespace NEvo.Booking.Monolith;

internal static class BookingUi
{
    private static readonly PathString[] Reserved = ["/api", "/internal", "/iam", "/health", "/alive"];

    public static void UseBookingUi(this WebApplication app)
    {
        var authority = app.Configuration[$"Authentication:Schemes:{BookingBearerAuthentication.IdentityScheme}:Authority"];
        app.MapGet("/config.json", () => new { authority, clientId = "booking" }).ExcludeFromDescription();

        var folder = app.Configuration["Ui:Path"] is { Length: > 0 } path
            ? Path.GetFullPath(path, app.Environment.ContentRootPath)
            : Path.Combine(AppContext.BaseDirectory, "ui");
        var page = Path.Combine(folder, "index.html");
        if (!File.Exists(page))
        {
            const string message = "Build the Booking UI with npm ci and npm run build in examples/BookingSystem/NEvo.Booking.Ui, then restart the monolith.";
            app.Logger.LogWarning("{Message} Missing {Page}", message, page);
            app.UseWhen(context => IsUiRequest(context) && context.Request.Path == "/",
                branch => branch.Run(context => Results.Text(message).ExecuteAsync(context)));
            return;
        }

        var files = new PhysicalFileProvider(folder);
        app.Lifetime.ApplicationStopped.Register(files.Dispose);
        app.UseStaticFiles(new StaticFileOptions
        {
            FileProvider = files,
            OnPrepareResponse = response =>
            {
                if (response.Context.Request.Path == "/index.html")
                    response.Context.Response.Headers.CacheControl = "no-cache";
            }
        });

        app.UseWhen(IsUiRequest, branch => branch.Run(context =>
        {
            if (Reserved.Any(prefix => context.Request.Path.StartsWithSegments(prefix)))
                return Results.NotFound().ExecuteAsync(context);

            context.Response.Headers.CacheControl = "no-cache";
            return Results.File(page, "text/html").ExecuteAsync(context);
        }));
    }

    private static bool IsUiRequest(HttpContext context) =>
        context.GetEndpoint() is null && (HttpMethods.IsGet(context.Request.Method) || HttpMethods.IsHead(context.Request.Method));
}
