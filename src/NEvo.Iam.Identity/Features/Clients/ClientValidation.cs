using NEvo.Iam.Features;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace NEvo.Iam.Identity.Features;

/// <summary>Write validation of the client commands: every failure is a validation failure.</summary>
internal static class ClientValidation
{
    /// <summary>A secret is generated, not chosen: the HTTP API sends 43 characters.</summary>
    public const int MinSecretLength = 32;

    private const int MaxIdLength = 100;

    private static readonly string[] Grants = [GrantTypes.AuthorizationCode, GrantTypes.ClientCredentials, GrantTypes.RefreshToken];

    public static Exception? ClientId(string? clientId)
        => string.IsNullOrEmpty(clientId) || clientId.Length > MaxIdLength || clientId.Any(c => char.IsWhiteSpace(c) || char.IsControl(c))
            ? IamValidation.Invalid($"A client id must be 1–{MaxIdLength} characters without spaces.")
            : null;

    public static Exception? Secret(string? secret)
        => secret is null || secret.Length < MinSecretLength || secret.Length > 200
            ? IamValidation.Invalid($"A client secret must be {MinSecretLength}–200 characters.")
            : null;

    /// <summary>Schemes a browser runs or renders as content of the page that sends the response.</summary>
    private static readonly string[] ScriptSchemes = ["javascript", "data", "vbscript"];

    public static Either<Exception, IReadOnlyList<Uri>> Uris(IReadOnlyList<string>? values)
    {
        var uris = new List<Uri>();
        foreach (var value in values ?? [])
        {
            // A path such as "/callback" parses as a file URI on some platforms.
            if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.IsFile || uri.Fragment.Length > 0
                || ScriptSchemes.Contains(uri.Scheme, StringComparer.OrdinalIgnoreCase)
                || value.Any(c => char.IsWhiteSpace(c) || char.IsControl(c)))
            {
                return IamValidation.Invalid($"'{value}' is not an absolute redirect URI without a fragment, or has a script scheme.");
            }

            uris.Add(uri);
        }

        return uris;
    }

    public static Exception? GrantTypesOf(IReadOnlyList<string>? grantTypes, bool confidential, int redirectUris)
    {
        if (grantTypes is not { Count: > 0 } || grantTypes.Except(Grants, StringComparer.Ordinal).Any())
            return IamValidation.Invalid($"A client needs grant types out of {string.Join(", ", Grants)}.");
        if (grantTypes.Contains(GrantTypes.ClientCredentials) && !confidential)
            return IamValidation.Invalid("The client credentials grant needs a confidential client.");
        return grantTypes.Contains(GrantTypes.AuthorizationCode) && redirectUris == 0
            ? IamValidation.Invalid("The authorization code grant needs a redirect URI.")
            : null;
    }
}
