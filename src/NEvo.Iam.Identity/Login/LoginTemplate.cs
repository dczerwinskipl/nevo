using System.Reflection;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.FileProviders;
using Microsoft.Net.Http.Headers;

namespace NEvo.Iam.Identity.Login;

/// <summary>
/// The files that draw the login pages. <c>index.html</c> is the page of every screen: IAM puts the address of the template's files
/// into <see cref="BaseMark"/> and the screen as JSON into <see cref="ScreenMark"/>, and writes no HTML of its own.
/// </summary>
internal abstract class LoginTemplate(string assetPath)
{
    public const string BaseMark = "{{base}}";
    public const string ScreenMark = "{{screen}}";
    protected const string Page = "index.html";

    private static readonly FileExtensionContentTypeProvider ContentTypes = new();

    public string AssetPath { get; } = assetPath;

    public abstract bool Draws(string kind);

    public abstract IResult File(HttpContext context, string path);

    protected abstract Task<string> ReadPageAsync(CancellationToken cancellationToken);

    public async Task<IResult> RenderAsync(HttpContext context, LoginScreen screen)
    {
        var headers = context.Response.Headers;
        headers.CacheControl = "no-store";
        // Another site must not draw these pages in a frame and lead a click. Added, not set: a policy of the host applies as well.
        headers.Append(HeaderNames.ContentSecurityPolicy, "frame-ancestors 'self'");
        // The address of the reset page has a token. "no-referrer" would also send "Origin: null" with the forms.
        headers["Referrer-Policy"] = "strict-origin";
        var page = await ReadPageAsync(context.RequestAborted);
        // The default encoder of System.Text.Json escapes '<', so the model cannot close its script element. The model goes in last:
        // it holds values of the request, which must not act as a mark.
        return Results.Content(
            page.Replace(BaseMark, HtmlEncoder.Default.Encode($"{context.Request.PathBase}{AssetPath}/"), StringComparison.Ordinal)
                .Replace(ScreenMark, JsonSerializer.Serialize(screen, LoginJson.Default.LoginScreen), StringComparison.Ordinal),
            "text/html; charset=utf-8");
    }

    protected static string ContentType(string path)
        => ContentTypes.TryGetContentType(path, out var type) ? type : "application/octet-stream";
}

/// <summary>The pages of this package, compiled from <c>poc/iam-ui/web/login</c> and embedded, so a host needs neither Node nor files.</summary>
internal sealed class DefaultLoginTemplate() : LoginTemplate("/_nevo/login")
{
    private const string Prefix = "login/";
    private static readonly Assembly Assembly = typeof(DefaultLoginTemplate).Assembly;

    private static readonly Dictionary<string, string> Files = Assembly.GetManifestResourceNames()
        .Where(name => name.StartsWith(Prefix, StringComparison.Ordinal))
        .ToDictionary(name => name[Prefix.Length..].Replace('\\', '/'), StringComparer.Ordinal);

    private static readonly Lazy<string> PageText = new(() =>
    {
        using var reader = new StreamReader(Open(Page));
        return reader.ReadToEnd();
    });

    public override bool Draws(string kind) => true;

    public override IResult File(HttpContext context, string path)
    {
        if (!Files.ContainsKey(path))
            return Results.NotFound();

        // Every file but the page has a hash of its content in the name.
        context.Response.Headers.CacheControl = "public, max-age=31536000, immutable";
        return Results.Stream(Open(path), ContentType(path));
    }

    protected override Task<string> ReadPageAsync(CancellationToken cancellationToken) => Task.FromResult(PageText.Value);

    private static Stream Open(string path) => Assembly.GetManifestResourceStream(Files[path])!;
}

/// <summary>A directory of the host (<see cref="IamLoginOptions.Template"/>). Changed files need no restart; a changed manifest does.</summary>
internal sealed class CustomLoginTemplate : LoginTemplate, IDisposable
{
    private const string ManifestFile = "template.json";

    private readonly string _directory;
    private readonly PhysicalFileProvider _files;
    private readonly string[] _screens;

    public CustomLoginTemplate(string directory) : base("/_nevo/login-template")
    {
        _directory = directory;
        _files = new PhysicalFileProvider(directory);
        _screens = [.. ReadManifest(directory)!.Screens!];
    }

    public override bool Draws(string kind) => _screens.Contains(kind);

    public override IResult File(HttpContext context, string path)
    {
        // The provider neither leaves its directory nor serves hidden files.
        var file = _files.GetFileInfo(path);
        if (file is not { Exists: true, PhysicalPath: { } physical })
            return Results.NotFound();

        context.Response.Headers.CacheControl = "no-cache";
        return Results.File(physical, ContentType(path), lastModified: file.LastModified);
    }

    protected override Task<string> ReadPageAsync(CancellationToken cancellationToken)
        => System.IO.File.ReadAllTextAsync(Path.Combine(_directory, Page), cancellationToken);

    /// <summary>Why the directory is no template; null when it is one.</summary>
    public static string? Error(string directory)
    {
        var page = Path.Combine(directory, Page);
        if (!System.IO.File.Exists(page))
            return $"'{page}' does not exist";
        if (!System.IO.File.ReadAllText(page).Contains(ScreenMark, StringComparison.Ordinal))
            return $"'{page}' has no {ScreenMark}, where the screen model goes";

        var manifest = Path.Combine(directory, ManifestFile);
        if (!System.IO.File.Exists(manifest))
            return $"'{manifest}' does not exist";
        LoginTemplateManifest? read;
        try
        {
            read = ReadManifest(directory);
        }
        catch (JsonException exception)
        {
            return $"'{manifest}' is not valid: {exception.Message}";
        }

        if (read is not { Contract: LoginScreen.CurrentContract })
            return $"'{manifest}' is for contract {read?.Contract}, and this version has contract {LoginScreen.CurrentContract}";
        if (read.Screens is not { Count: > 0 })
            return $"'{manifest}' lists no screens";
        return read.Screens.FirstOrDefault(screen => !LoginScreenKind.All.Contains(screen)) is { } unknown
            ? $"'{manifest}' lists the unknown screen '{unknown}'; the screens are {string.Join(", ", LoginScreenKind.All)}"
            : null;
    }

    public void Dispose() => _files.Dispose();

    private static LoginTemplateManifest? ReadManifest(string directory)
        => JsonSerializer.Deserialize(System.IO.File.ReadAllText(Path.Combine(directory, ManifestFile)), LoginJson.Default.LoginTemplateManifest);
}
