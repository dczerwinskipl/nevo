using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using NEvo.Iam.Ui.Internal;

namespace NEvo.Iam.AdminUi;

public sealed class AdminUiOptions
{
    /// <summary>The identity host; null when it is the host that serves the panel.</summary>
    public string? Authority { get; set; }

    /// <summary>A public client with the redirect URI <c>{panel}/callback</c>.</summary>
    public string ClientId { get; set; } = "iam-admin";
}

/// <summary>
/// The admin block: static files and one configuration document. It references no IAM package, because it only talks to the public
/// API, so any host, or a plain web server, can serve it.
/// </summary>
public static class AdminUiEndpoints
{
    private static readonly EmbeddedSite Site = new(typeof(AdminUiEndpoints).Assembly);

    public static IEndpointRouteBuilder MapNevoIamAdminUi(
        this IEndpointRouteBuilder endpoints, string path = "/admin", Action<AdminUiOptions>? configure = null)
    {
        var options = new AdminUiOptions();
        configure?.Invoke(options);
        path = "/" + path.Trim('/');

        endpoints.MapGet(path + "/config.json", () => Results.Json(new { options.Authority, options.ClientId })).ExcludeFromDescription();
        endpoints.MapGet(path + "/{**file}", (HttpContext context, string? file) =>
            file is { Length: > 0 } and not "index.html" && Site.Contains(file) ? Site.File(context, file)
            : file?.StartsWith("assets/", StringComparison.Ordinal) == true ? Results.NotFound()
            : Index(context, path)).ExcludeFromDescription();
        return endpoints;
    }

    // Every other path is a route of the panel.
    private static IResult Index(HttpContext context, string path)
    {
        using var reader = new StreamReader(Site.Open("index.html"));
        var root = HtmlEncoder.Default.Encode($"{context.Request.PathBase}{path.TrimEnd('/')}/");
        context.Response.Headers.CacheControl = "no-cache";
        return Results.Content(reader.ReadToEnd().Replace("<base href=\"/\" />", $"<base href=\"{root}\" />"), "text/html; charset=utf-8");
    }
}
