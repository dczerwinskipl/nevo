using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using NEvo.Iam.Identity;

namespace NEvo.ExampleApp.Identity.Api;

/// <summary>
/// The reference login UI of the identity host: plain HTML forms over <see cref="IIamSignInService"/> and
/// <see cref="IIamAccountSelfService"/>. Every POST needs an antiforgery token, and every failure looks the same.
/// </summary>
public static class LoginUi
{
    public const string Login = "/Account/Login";
    public const string TwoFactor = "/Account/TwoFactor";
    public const string ForgotPassword = "/Account/ForgotPassword";
    public const string ResetPassword = "/Account/ResetPassword";
    public const string Mfa = "/Account/Mfa";
    public const string MfaConfirm = "/Account/Mfa/Confirm";

    public const string SignInFailed = "Sign-in failed.";

    public static IEndpointRouteBuilder MapIdentityLoginUi(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet(Login, (HttpContext context) => LoginPage(context, ReturnUrl(context.Request.Query["ReturnUrl"])))
            .ExcludeFromDescription();
        endpoints.MapPost(Login, async (HttpContext context, IAntiforgery antiforgery, IIamSignInService signIn) =>
        {
            if (!await antiforgery.IsRequestValidAsync(context))
                return Results.BadRequest();

            var form = await context.Request.ReadFormAsync(context.RequestAborted);
            var returnUrl = ReturnUrl(form["ReturnUrl"]);
            var result = await signIn.PasswordSignInAsync(
                form["UserName"].ToString(), form["Password"].ToString(), persistent: false, context.RequestAborted);

            return result.Match(
                outcome => outcome switch
                {
                    IamSignInResult.Succeeded => Results.LocalRedirect(returnUrl),
                    IamSignInResult.RequiresTwoFactor => TwoFactorPage(context, returnUrl),
                    IamSignInResult.MfaEnrollmentRequired => Results.LocalRedirect("~" + Mfa),
                    _ => LoginPage(context, returnUrl, SignInFailed)
                },
                _ => LoginPage(context, returnUrl, SignInFailed));
        }).ExcludeFromDescription();

        endpoints.MapPost(TwoFactor, async (HttpContext context, IAntiforgery antiforgery, IIamSignInService signIn) =>
        {
            if (!await antiforgery.IsRequestValidAsync(context))
                return Results.BadRequest();

            var form = await context.Request.ReadFormAsync(context.RequestAborted);
            var returnUrl = ReturnUrl(form["ReturnUrl"]);
            var result = await signIn.TwoFactorSignInAsync(form["Code"].ToString(), persistent: false, context.RequestAborted);
            if (result.Match(outcome => outcome == IamSignInResult.Succeeded, _ => false))
                return Results.LocalRedirect(returnUrl);

            // Stay on the second step only while its challenge is valid.
            var challenge = await context.AuthenticateAsync(IdentityConstants.TwoFactorUserIdScheme);
            return challenge.Succeeded ? TwoFactorPage(context, returnUrl, SignInFailed) : LoginPage(context, returnUrl, SignInFailed);
        }).ExcludeFromDescription();

        MapPasswordReset(endpoints);
        MapMfaEnrollment(endpoints);
        return endpoints;
    }

    private static void MapPasswordReset(IEndpointRouteBuilder endpoints)
    {
        const string sent = "If the account exists, a password reset message has been sent.";

        endpoints.MapGet(ForgotPassword, (HttpContext context) => ForgotPage(context)).ExcludeFromDescription();
        endpoints.MapPost(ForgotPassword, async (HttpContext context, IAntiforgery antiforgery, IIamAccountSelfService accounts) =>
        {
            if (!await antiforgery.IsRequestValidAsync(context))
                return Results.BadRequest();

            var form = await context.Request.ReadFormAsync(context.RequestAborted);
            var result = await accounts.RequestPasswordResetAsync(form["UserName"].ToString(), context.RequestAborted);
            return result.Match(_ => ForgotPage(context, sent), _ => ForgotPage(context, "The request failed. Try again later."));
        }).ExcludeFromDescription();

        endpoints.MapGet(ResetPassword, (HttpContext context)
            => ResetPage(context, context.Request.Query["userId"].ToString(), context.Request.Query["token"].ToString()))
            .ExcludeFromDescription();
        endpoints.MapPost(ResetPassword, async (HttpContext context, IAntiforgery antiforgery, IIamAccountSelfService accounts) =>
        {
            if (!await antiforgery.IsRequestValidAsync(context))
                return Results.BadRequest();

            var form = await context.Request.ReadFormAsync(context.RequestAborted);
            var (userId, token) = (form["UserId"].ToString(), form["Token"].ToString());
            var result = await accounts.ResetPasswordAsync(userId, token, form["Password"].ToString(), context.RequestAborted);
            return result.Match(
                _ => Page("Password changed", $"""<p>Your password was changed.</p><p>{Link(context, Login, "Sign in")}</p>"""),
                _ => ResetPage(context, userId, token, "The password was not changed. The link may have expired, or the password is too weak."));
        }).ExcludeFromDescription();
    }

    private static void MapMfaEnrollment(IEndpointRouteBuilder endpoints)
    {
        const string failed = "Enrollment failed. Sign in again and retry.";

        endpoints.MapGet(Mfa, (HttpContext context) => MfaPage(context)).ExcludeFromDescription();
        endpoints.MapPost(Mfa, async (HttpContext context, IAntiforgery antiforgery, IIamAccountSelfService accounts) =>
        {
            if (!await antiforgery.IsRequestValidAsync(context))
                return Results.BadRequest();

            var form = await context.Request.ReadFormAsync(context.RequestAborted);
            var code = form["AuthorizationCode"].ToString();
            // Issued now: for a signed-in account the next call renews the session, which would bind the form below to a user that the
            // confirming request does not have.
            antiforgery.GetAndStoreTokens(context);
            var result = await accounts.BeginMfaEnrollmentAsync(code.Length == 0 ? null : code, context.RequestAborted);
            return result.Match(
                enrollment => ConfirmPage(context, $"""
                    <p>Add this key to your authenticator application, then enter the code it shows.</p>
                    <p>Key: <code id="shared-key">{Encode(enrollment.SharedKey)}</code></p>
                    <p><a href="{Encode(enrollment.AuthenticatorUri)}">Open in the authenticator</a></p>
                    """),
                _ => MfaPage(context, failed));
        }).ExcludeFromDescription();

        endpoints.MapPost(MfaConfirm, async (HttpContext context, IAntiforgery antiforgery, IIamAccountSelfService accounts) =>
        {
            if (!await antiforgery.IsRequestValidAsync(context))
                return Results.BadRequest();

            var form = await context.Request.ReadFormAsync(context.RequestAborted);
            var result = await accounts.CompleteMfaEnrollmentAsync(form["Code"].ToString(), context.RequestAborted);
            return result.Match(
                codes => Page("Recovery codes", $"""
                    <p>Save these recovery codes now. They are not shown again.</p>
                    <ul>{string.Concat(codes.Select(c => $"<li><code>{Encode(c)}</code></li>"))}</ul>
                    <p>{Link(context, Login, "Sign in")}</p>
                    """),
                _ => ConfirmPage(context, "<p>The code was not accepted.</p>"));
        }).ExcludeFromDescription();
    }

    private static IResult LoginPage(HttpContext context, string returnUrl, string? message = null)
        => Page("Sign in", Form(context, Login, message, $"""
            {Hidden("ReturnUrl", returnUrl)}
            <label>User name <input name="UserName" autocomplete="username" required></label>
            <label>Password <input name="Password" type="password" autocomplete="current-password" required></label>
            <button type="submit">Sign in</button>
            """) + $"""<p>{Link(context, ForgotPassword, "Forgot your password?")}</p>""");

    private static IResult TwoFactorPage(HttpContext context, string returnUrl, string? message = null)
        => Page("Second factor", Form(context, TwoFactor, message, $"""
            {Hidden("ReturnUrl", returnUrl)}
            <label>Authenticator or recovery code <input name="Code" autocomplete="one-time-code" required></label>
            <button type="submit">Verify</button>
            """));

    private static IResult ForgotPage(HttpContext context, string? message = null)
        => Page("Reset password", Form(context, ForgotPassword, message, """
            <label>User name or email <input name="UserName" required></label>
            <button type="submit">Send</button>
            """));

    private static IResult ResetPage(HttpContext context, string userId, string token, string? message = null)
        => Page("New password", Form(context, ResetPassword, message, $"""
            {Hidden("UserId", userId)}{Hidden("Token", token)}
            <label>New password <input name="Password" type="password" autocomplete="new-password" required></label>
            <button type="submit">Change</button>
            """));

    private static IResult MfaPage(HttpContext context, string? message = null)
        => Page("Set up a second factor", Form(context, Mfa, message, """
            <label>Authorization code (administrators only) <input name="AuthorizationCode" autocomplete="off"></label>
            <button type="submit">Start</button>
            """));

    private static IResult ConfirmPage(HttpContext context, string intro)
        => Page("Confirm the authenticator", intro + Form(context, MfaConfirm, null, """
            <label>Code <input name="Code" autocomplete="one-time-code" required></label>
            <button type="submit">Confirm</button>
            """));

    private static string Form(HttpContext context, string action, string? message, string fields)
    {
        var tokens = context.RequestServices.GetRequiredService<IAntiforgery>().GetAndStoreTokens(context);
        var alert = message is null ? "" : $"""<p role="alert">{Encode(message)}</p>""";
        return $"""
            {alert}<form method="post" action="{Encode(context.Request.PathBase + action)}">
            {Hidden(tokens.FormFieldName, tokens.RequestToken!)}
            {fields}
            </form>
            """;
    }

    private static string Link(HttpContext context, string path, string text)
        => $"""<a href="{Encode(context.Request.PathBase + path)}">{text}</a>""";

    private static string Hidden(string name, string value)
        => $"""<input type="hidden" name="{Encode(name)}" value="{Encode(value)}">""";

    private static IResult Page(string title, string body)
        => Results.Content(
            $"""<!doctype html><html lang="en"><head><meta charset="utf-8"><title>{title}</title></head><body><h1>{title}</h1>{body}</body></html>""",
            "text/html; charset=utf-8");

    private static string Encode(string value) => HtmlEncoder.Default.Encode(value);

    // Only a path of this host, so the login page is no open redirect.
    private static string ReturnUrl(string? value)
        => value is ['/', ..] and not ['/', '/' or '\\', ..] ? value : "/";
}
