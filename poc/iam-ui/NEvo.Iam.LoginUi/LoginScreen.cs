using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Http;

namespace NEvo.Iam.LoginUi;

/// <summary>
/// One login page, without its appearance. A renderer turns it into HTML; the answer is an ordinary form POST to
/// <see cref="Action"/> with every <see cref="Hidden"/> field. This is the contract a replacement UI implements.
/// </summary>
public sealed record LoginScreen(string Kind)
{
    public required string Product { get; init; }

    /// <summary>The registered name of the application that asked for the sign-in, when one did.</summary>
    public string? Application { get; init; }

    public string? Action { get; init; }

    /// <summary>Includes the antiforgery token.</summary>
    public IReadOnlyDictionary<string, string> Hidden { get; init; } = new Dictionary<string, string>();

    /// <summary>A stable code, for example <c>sign-in-failed</c>. The renderer owns the text.</summary>
    public string? Error { get; init; }

    public string? Notice { get; init; }

    public required LoginLinks Links { get; init; }

    public string? SharedKey { get; init; }

    public string? AuthenticatorUri { get; init; }

    public IReadOnlyList<string>? RecoveryCodes { get; init; }

    /// <summary>What the host asks of a new password, on the page that sets one.</summary>
    public PasswordRules? PasswordRules { get; init; }
}

public sealed record PasswordRules(int Length, bool Uppercase, bool Lowercase, bool Digit, bool Symbol);

/// <param name="Home">Where the host sends a user who came from no application.</param>
public sealed record LoginLinks(string Login, string ForgotPassword, string Home);

/// <summary>Replace this service to keep the endpoints and their protections, and draw the pages yourself.</summary>
public interface ILoginScreenRenderer
{
    IResult Render(HttpContext context, LoginScreen screen);
}

public sealed class LoginUiOptions
{
    public string Product { get; set; } = "nevo Identity";

    /// <summary>
    /// A directory with <c>login.js</c> and <c>login.css</c> that replaces the default theme. The page, its model and the endpoints
    /// stay the same, so a theme is static files and needs no rebuild of the host.
    /// </summary>
    public string? Theme { get; set; }

    /// <summary>Origin of a running Vite dev server; empty uses the frontend embedded in the package.</summary>
    public string? DevServer { get; set; }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(LoginScreen))]
internal sealed partial class LoginScreenJson : JsonSerializerContext;
