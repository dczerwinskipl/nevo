using System.Reflection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.StaticFiles;

namespace NEvo.Iam.Ui.Internal;

/// <summary>The built frontend of one block, embedded in its assembly, so the host needs neither Node nor static file middleware.</summary>
internal sealed class EmbeddedSite(Assembly assembly)
{
    private const string Prefix = "web/";
    private static readonly FileExtensionContentTypeProvider ContentTypes = new();

    private readonly Dictionary<string, string> _files = assembly.GetManifestResourceNames()
        .Where(name => name.StartsWith(Prefix, StringComparison.Ordinal))
        .ToDictionary(name => name[Prefix.Length..].Replace('\\', '/'), StringComparer.Ordinal);

    /// <summary>Changes with every build of the block; it makes the URLs of files without a hash in their name cacheable.</summary>
    public string Version { get; } = assembly.ManifestModule.ModuleVersionId.ToString("N")[..12];

    public bool Contains(string path) => _files.ContainsKey(path);

    public Stream Open(string path) => assembly.GetManifestResourceStream(_files[path])!;

    public IResult File(HttpContext context, string path)
    {
        if (!Contains(path))
            return Results.NotFound();

        context.Response.Headers.CacheControl = "public, max-age=31536000, immutable";
        return Results.Stream(Open(path), ContentTypes.TryGetContentType(path, out var type) ? type : "application/octet-stream");
    }
}
