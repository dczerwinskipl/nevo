using System.Reflection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.StaticFiles;

namespace NEvo.Iam.AdminUi;

/// <summary>The built console, embedded in this assembly, so a host needs neither Node nor files.</summary>
internal static class EmbeddedSite
{
    private const string Prefix = "web/";
    private static readonly Assembly Assembly = typeof(EmbeddedSite).Assembly;
    private static readonly FileExtensionContentTypeProvider ContentTypes = new();

    private static readonly Dictionary<string, string> Files = Assembly.GetManifestResourceNames()
        .Where(name => name.StartsWith(Prefix, StringComparison.Ordinal))
        .ToDictionary(name => name[Prefix.Length..].Replace('\\', '/'), StringComparer.Ordinal);

    public static bool Contains(string path) => Files.ContainsKey(path);

    public static Stream Open(string path) => Assembly.GetManifestResourceStream(Files[path])!;

    /// <summary>Every file but the page has a hash of its content in the name.</summary>
    public static IResult File(HttpContext context, string path)
    {
        context.Response.Headers.CacheControl = "public, max-age=31536000, immutable";
        return Results.Stream(Open(path), ContentTypes.TryGetContentType(path, out var type) ? type : "application/octet-stream");
    }
}
