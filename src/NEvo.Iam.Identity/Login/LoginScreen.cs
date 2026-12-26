using System.Text.Json.Serialization;

namespace NEvo.Iam.Identity.Login;

/// <summary>
/// One login page without its appearance: the JSON a template receives. The answer is a form POST to <see cref="Action"/> with every
/// <see cref="Hidden"/> field. The contract is documented in <c>docs/usage/iam-login-pages.md</c>; a change that breaks a template
/// raises <see cref="CurrentContract"/>.
/// </summary>
internal sealed record LoginScreen(string Kind)
{
    public const int CurrentContract = 1;

    public int Contract => CurrentContract;

    public required LoginBrand Brand { get; init; }

    /// <summary>The registered name of the application that asked for the sign-in, when one did.</summary>
    public string? Application { get; init; }

    public string? Action { get; init; }

    /// <summary>Includes the antiforgery token.</summary>
    public IReadOnlyDictionary<string, string> Hidden { get; init; } = new Dictionary<string, string>();

    /// <summary>A stable code, for example <c>sign-in-failed</c>. The template owns the text.</summary>
    public string? Error { get; init; }

    public string? Notice { get; init; }

    public required LoginLinks Links { get; init; }

    public string? SharedKey { get; init; }

    /// <summary>The <c>otpauth</c> address of a QR code.</summary>
    public string? AuthenticatorUri { get; init; }

    public IReadOnlyList<string>? RecoveryCodes { get; init; }

    /// <summary>What the host asks of a new password, on the page that sets one.</summary>
    public LoginPasswordRules? PasswordRules { get; init; }
}

internal static class LoginScreenKind
{
    public const string Login = "login";
    public const string TwoFactor = "two-factor";
    public const string ForgotPassword = "forgot-password";
    public const string ResetPassword = "reset-password";
    public const string PasswordChanged = "password-changed";
    public const string MfaStart = "mfa-start";
    public const string MfaConfirm = "mfa-confirm";
    public const string RecoveryCodes = "recovery-codes";
    public const string Logout = "logout";

    public static readonly string[] All =
        [Login, TwoFactor, ForgotPassword, ResetPassword, PasswordChanged, MfaStart, MfaConfirm, RecoveryCodes, Logout];
}

internal sealed record LoginBrand(string Name, LoginLogo? Logo, string? Color);

internal sealed record LoginLogo(string Light, string Dark);

internal sealed record LoginPasswordRules(int Length, bool Uppercase, bool Lowercase, bool Digit, bool Symbol);

/// <summary>The first three keep the return address, so the user still gets to the application after a detour.</summary>
/// <param name="Home">Where the host sends a user who came from no application.</param>
/// <param name="Continue">Where the user was going: the application that asked for the sign-in, or <paramref name="Home"/>.</param>
internal sealed record LoginLinks(string Login, string ForgotPassword, string Mfa, string Home, string Continue);

/// <summary>The <c>template.json</c> of a custom template.</summary>
internal sealed record LoginTemplateManifest(int Contract, IReadOnlyList<string>? Screens);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(LoginScreen))]
[JsonSerializable(typeof(LoginTemplateManifest))]
internal sealed partial class LoginJson : JsonSerializerContext;
