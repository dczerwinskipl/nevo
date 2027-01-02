using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Net.Http.Headers;

namespace NEvo.Iam.AdminUi;

public sealed class AdminUiOptions
{
    /// <summary>The identity host; null when it is the host that serves the panel.</summary>
    public string? Authority { get; set; }

    /// <summary>A public client with the redirect URI <c>{panel}/callback</c>.</summary>
    public string ClientId { get; set; } = "iam-admin";

    /// <summary>Where the identity host has mapped the management API (<c>MapNevoIam</c>). It belongs to <see cref="Authority"/>.</summary>
    public string ApiBasePath { get; set; } = "/iam";
}

/// <summary>
/// The admin console: static files and one configuration document. It references no IAM package, because it only talks to the public
/// API, so any host, or a plain web server, can serve it.
/// </summary>
public static class AdminUiEndpoints
{
    /// <param name="path">Where the console is; <c>/</c> gives it the whole host, except for what the host maps itself.</param>
    /// <exception cref="ArgumentException"><see cref="AdminUiOptions.ApiBasePath"/> is not a path.</exception>
    public static IEndpointRouteBuilder MapNevoIamAdminUi(
        this IEndpointRouteBuilder endpoints, string path = "/admin", Action<AdminUiOptions>? configure = null)
    {
        var options = new AdminUiOptions();
        configure?.Invoke(options);
        var apiBasePath = PathOfApi(options.ApiBasePath);
        var prefix = path.Trim('/') is { Length: > 0 } segments ? "/" + segments : "";

        endpoints.MapGet(prefix + "/config.json", () => Results.Json(new { options.Authority, options.ClientId, ApiBasePath = apiBasePath })).ExcludeFromDescription();
        endpoints.MapGet(prefix + "/{**file}", (HttpContext context, string? file) =>
            file is { Length: > 0 } and not "index.html" && EmbeddedSite.Contains(file) ? EmbeddedSite.File(context, file)
            : file?.StartsWith("assets/", StringComparison.Ordinal) == true ? Results.NotFound()
            : Index(context, prefix)).ExcludeFromDescription();
        return endpoints;
    }

    // The console puts it after the address of the identity host, so it must be a path and nothing else.
    private static string PathOfApi(string path)
    {
        ArgumentNullException.ThrowIfNull(path, nameof(AdminUiOptions.ApiBasePath));
        if (!path.StartsWith('/') || path.Contains('?') || path.Contains('#') || path.Contains("//", StringComparison.Ordinal))
            throw new ArgumentException(
                $"{nameof(AdminUiOptions.ApiBasePath)} must begin with / and contain no ?, # or //, but is '{path}'.", nameof(AdminUiOptions.ApiBasePath));

        return path.TrimEnd('/');
    }

    // Every other path is a route of the panel.
    private static IResult Index(HttpContext context, string prefix)
    {
        using var reader = new StreamReader(EmbeddedSite.Open("index.html"));
        var root = HtmlEncoder.Default.Encode($"{context.Request.PathBase}{prefix}/");
        var headers = context.Response.Headers;
        headers.CacheControl = "no-cache";
        // Another site must not draw the console in a frame and lead a click. Added, not set: a policy of the host applies as well.
        headers.Append(HeaderNames.ContentSecurityPolicy, "frame-ancestors 'self'");
        return Results.Content(reader.ReadToEnd().Replace("<base href=\"/\" />", $"<base href=\"{root}\" />"), "text/html; charset=utf-8");
    }
}
