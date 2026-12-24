using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.WebUtilities;

namespace NEvo.Iam.Identity.Login;

/// <summary>Where the user was going when a login page came up. Every page of the sign-in hands it on.</summary>
internal static class IamReturnUrl
{
    public const string Parameter = "ReturnUrl";

    /// <summary>Nowhere in particular: the root of the host, below its PathBase.</summary>
    public const string Root = "~/";

    public static string Of(HttpContext context) => Local(context.Request.Query[Parameter]);

    public static string Of(IFormCollection form) => Local(form[Parameter]);

    public static string AddTo(string address, string returnUrl)
        => returnUrl == Root ? address : QueryHelpers.AddQueryString(address, Parameter, returnUrl);

    // Only a path on the same origin, so the login pages are no open redirect. It may lie outside PathBase: an application next to the host
    // signs in here too. A browser drops tabs and line breaks from an address, which
    // would turn "/<tab>/other.host" into another host.
    private static string Local(string? value)
        => value is ['/', ..] and not ['/', '/' or '\\', ..] && !value.Any(char.IsControl) ? value : Root;
}
