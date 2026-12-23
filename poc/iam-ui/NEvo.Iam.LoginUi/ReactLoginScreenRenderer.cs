using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.Extensions.FileProviders;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;
using NEvo.Iam.Ui.Internal;

namespace NEvo.Iam.LoginUi;

/// <summary>The default: an empty page, the screen as JSON, and the Nevo UI frontend of this package.</summary>
internal sealed class ReactLoginScreenRenderer(IOptions<LoginUiOptions> options) : ILoginScreenRenderer
{
    internal const string AssetPath = "/_nevo/login";
    private static readonly EmbeddedSite Site = new(typeof(ReactLoginScreenRenderer).Assembly);

    private readonly PhysicalFileProvider? _theme = options.Value.Theme is { Length: > 0 } theme
        ? new PhysicalFileProvider(Path.GetFullPath(theme))
        : null;

    /// <summary>A file of the theme. The provider does not leave its directory.</summary>
    public IResult Asset(HttpContext context, string path)
    {
        if (_theme is null)
            return Site.File(context, path);

        var file = _theme.GetFileInfo(path);
        if (!file.Exists)
            return Results.NotFound();
        context.Response.Headers.CacheControl = "no-cache";
        return Results.Stream(file.CreateReadStream(),
            new FileExtensionContentTypeProvider().TryGetContentType(path, out var type) ? type : "application/octet-stream");
    }

    public IResult Render(HttpContext context, LoginScreen screen)
    {
        context.Response.Headers.CacheControl = "no-store";
        // The default encoder of System.Text.Json escapes '<', so the model cannot close its script element.
        var model = JsonSerializer.Serialize(screen, LoginScreenJson.Default.LoginScreen);
        return Results.Content(
            $"""
             <!doctype html><html lang="en" data-nevo-theme="dark"><head><meta charset="utf-8">
             <meta name="viewport" content="width=device-width, initial-scale=1.0">
             <title>{HtmlEncoder.Default.Encode(screen.Product)}</title>
             {Assets(context)}</head><body><div id="root"></div>
             <script type="application/json" id="nevo-iam-screen">{model}</script></body></html>
             """,
            "text/html; charset=utf-8");
    }

    private string Assets(HttpContext context)
    {
        if (options.Value.DevServer is { Length: > 0 } dev)
            // What Vite puts into a page it serves itself.
            return $$"""
                <script type="module">import refresh from "{{dev}}/@react-refresh"; refresh.injectIntoGlobalHook(window);
                window.$RefreshReg$ = () => {}; window.$RefreshSig$ = () => (type) => type;</script>
                <script type="module" src="{{dev}}/@vite/client"></script>
                <script type="module" src="{{dev}}/login/main.tsx"></script>
                """;

        var assets = HtmlEncoder.Default.Encode(context.Request.PathBase + AssetPath);
        return $"""
            <link rel="stylesheet" href="{assets}/login.css?v={Site.Version}">
            <script type="module" src="{assets}/login.js?v={Site.Version}"></script>
            """;
    }
}
