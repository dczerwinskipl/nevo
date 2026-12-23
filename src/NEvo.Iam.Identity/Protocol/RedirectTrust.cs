using System.Text.RegularExpressions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NEvo.Core;
using OpenIddict.Abstractions;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace NEvo.Iam.Identity.Protocol;

/// <summary>
/// Where the host lets authorization codes and sign-outs go (<c>Iam:Identity:TrustedRedirectUris</c>, architecture §7f). The
/// list is read once, and URIs are compared as written: no normalization, wildcard or prefix. An empty list trusts nothing,
/// except in Development, where it trusts every well-formed URI.
/// </summary>
internal sealed partial class RedirectTrust(
    IOptions<IamIdentityOptions> options, IamIdentityRegistration registration, ILogger<RedirectTrust> logger) : IHostedService
{
    private readonly System.Collections.Generic.HashSet<string> _trusted = new(Check.Null(options).Value.TrustedRedirectUris, StringComparer.Ordinal);
    private readonly bool _development = Check.Null(registration).IsDevelopment;

    /// <summary>Whether a client of this type may be sent to <paramref name="uri"/>.</summary>
    public bool IsTrusted(string uri, bool publicClient)
    {
        if (_trusted.Count == 0)
            return _development && Parse(uri) is not null;

        // Outside Development the exceptions for native applications belong to public clients only.
        return _trusted.Contains(uri)
               && (_development || publicClient || Parse(uri) is not { } parsed || !IsNativeException(uri, parsed));
    }

    /// <summary>Whether <b>all</b> redirect URIs registered for the client are trusted.</summary>
    public async Task<bool> TrustsRedirectUrisAsync(
        IOpenIddictApplicationManager applications, object application, CancellationToken cancellationToken)
    {
        var publicClient = await applications.HasClientTypeAsync(application, ClientTypes.Public, cancellationToken);
        var registered = await applications.GetRedirectUrisAsync(application, cancellationToken);
        return registered.All(uri => IsTrusted(uri, publicClient));
    }

    /// <summary>Why <paramref name="entry"/> cannot be in the list, or null.</summary>
    public static string? EntryError(string? entry, bool development)
    {
        if (entry is null || Parse(entry) is not { } uri)
            return "it is not an absolute URI";
        if (entry.Contains('#'))
            return "it has a fragment";
        if (uri.UserInfo.Length > 0 || Authority().Match(entry).Value.Contains('@'))
            return "it has user information";
        if (entry.Contains('*'))
            return "it contains '*': wildcards are not supported";
        return development || uri.Scheme == Uri.UriSchemeHttps || IsNativeException(entry, uri)
            ? null
            : "outside Development it must use https, http on 127.0.0.1 or [::1] with a fixed port, or a private-use scheme in "
              + "reverse-domain form";
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        if (_trusted.Count == 0)
        {
            if (_development)
                logger.LogWarning("Iam:Identity:TrustedRedirectUris is empty: in Development every redirect URI is trusted.");
            else
                logger.LogWarning("Iam:Identity:TrustedRedirectUris is empty: no redirect URI is trusted, so only client credentials work.");
        }

        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    // A path such as "/callback" parses as a file URI on some platforms, so the text must start with the scheme.
    private static Uri? Parse(string value)
        => !value.Any(c => char.IsWhiteSpace(c) || char.IsControl(c))
           && Uri.TryCreate(value, UriKind.Absolute, out var uri) && !uri.IsFile
           && value.StartsWith(uri.Scheme + ":", StringComparison.OrdinalIgnoreCase)
            ? uri
            : null;

    // RFC 8252: a loopback literal with a fixed port, or a private-use scheme. Read from the text, which Uri would normalize.
    private static bool IsNativeException(string value, Uri uri)
        => Loopback().IsMatch(value) || PrivateUseScheme().IsMatch(uri.Scheme);

    [GeneratedRegex(@"^http://(127\.0\.0\.1|\[::1\]):[1-9][0-9]{0,4}(?=$|[/?])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Loopback();

    [GeneratedRegex(@"^[a-z][a-z0-9-]*(\.[a-z0-9-]+)+$", RegexOptions.CultureInvariant)]
    private static partial Regex PrivateUseScheme();

    [GeneratedRegex(@"(?<=://)[^/?#]*", RegexOptions.CultureInvariant)]
    private static partial Regex Authority();
}
