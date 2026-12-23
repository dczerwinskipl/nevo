using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using OpenIddict.Abstractions;
using OpenIddict.Server.AspNetCore;
using NEvo.Iam.Identity;

namespace NEvo.Iam.LoginUi;

/// <summary>
/// The login block. The flow is that of the example's <c>LoginUi.cs</c>: every POST needs an antiforgery token, every failure looks
/// the same, and only <see cref="ILoginScreenRenderer"/> knows HTML.
/// </summary>
public static class LoginUiEndpoints
{
    public const string Login = "/Account/Login";
    public const string TwoFactor = "/Account/TwoFactor";
    public const string ForgotPassword = "/Account/ForgotPassword";
    public const string ResetPassword = "/Account/ResetPassword";
    public const string Mfa = "/Account/Mfa";
    public const string MfaConfirm = "/Account/Mfa/Confirm";
    private const string Logout = "/connect/logout";

    public static IServiceCollection AddNevoIamLoginUi(this IServiceCollection services, Action<LoginUiOptions>? configure = null)
    {
        services.AddOptions<LoginUiOptions>().Configure(options => configure?.Invoke(options));
        services.AddSingleton<ReactLoginScreenRenderer>();
        services.TryAddSingleton<ILoginScreenRenderer>(sp => sp.GetRequiredService<ReactLoginScreenRenderer>());
        return services;
    }

    public static IEndpointRouteBuilder MapNevoIamLoginUi(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet(ReactLoginScreenRenderer.AssetPath + "/{**path}",
            (HttpContext context, string path) => context.RequestServices.GetRequiredService<ReactLoginScreenRenderer>().Asset(context, path))
            .ExcludeFromDescription();
        MapLogout(endpoints);

        // A Delegate: as a RequestDelegate the result would be dropped and the page stay empty.
        endpoints.MapGet(Login, (Delegate)((HttpContext context) => LoginPageAsync(context, ReturnUrl(context.Request.Query["ReturnUrl"])))).ExcludeFromDescription();
        Post<IIamSignInService>(endpoints, Login, async (context, form, signIn) =>
        {
            var returnUrl = ReturnUrl(form["ReturnUrl"]);
            var result = await signIn.PasswordSignInAsync(
                form["UserName"].ToString(), form["Password"].ToString(), persistent: false, context.RequestAborted);
            return result.Match(outcome => outcome, _ => IamSignInResult.Failed) switch
            {
                IamSignInResult.Succeeded => Results.LocalRedirect(returnUrl),
                IamSignInResult.RequiresTwoFactor => Page(context, "two-factor", TwoFactor, returnUrl: returnUrl),
                IamSignInResult.MfaEnrollmentRequired => Results.LocalRedirect("~" + Mfa),
                _ => await LoginPageAsync(context, returnUrl, "sign-in-failed")
            };
        });

        Post<IIamSignInService>(endpoints, TwoFactor, async (context, form, signIn) =>
        {
            var returnUrl = ReturnUrl(form["ReturnUrl"]);
            var result = await signIn.TwoFactorSignInAsync(form["Code"].ToString(), persistent: false, context.RequestAborted);
            if (result.Match(outcome => outcome == IamSignInResult.Succeeded, _ => false))
                return Results.LocalRedirect(returnUrl);

            // Stay on the second step only while its challenge is valid.
            var challenge = await context.AuthenticateAsync(IdentityConstants.TwoFactorUserIdScheme);
            return challenge.Succeeded
                ? Page(context, "two-factor", TwoFactor, "sign-in-failed", returnUrl)
                : await LoginPageAsync(context, returnUrl, "sign-in-failed");
        });

        Get(endpoints, ForgotPassword, context => Page(context, "forgot-password", ForgotPassword));
        Post<IIamAccountSelfService>(endpoints, ForgotPassword, async (context, form, accounts) =>
        {
            var result = await accounts.RequestPasswordResetAsync(form["UserName"].ToString(), context.RequestAborted);
            return result.Match(
                _ => Render(context, Screen(context, "forgot-password", ForgotPassword) with { Notice = "reset-sent" }),
                _ => Page(context, "forgot-password", ForgotPassword, "request-failed"));
        });

        Get(endpoints, ResetPassword, context => ResetPage(
            context, context.Request.Query["userId"].ToString(), context.Request.Query["token"].ToString()));
        Post<IIamAccountSelfService>(endpoints, ResetPassword, async (context, form, accounts) =>
        {
            var (userId, token) = (form["UserId"].ToString(), form["Token"].ToString());
            var result = await accounts.ResetPasswordAsync(userId, token, form["Password"].ToString(), context.RequestAborted);
            return result.Match(
                _ => Page(context, "password-changed"),
                _ => ResetPage(context, userId, token, "password-not-changed"));
        });

        Get(endpoints, Mfa, context => Page(context, "mfa-start", Mfa));
        Post<IIamAccountSelfService>(endpoints, Mfa, async (context, form, accounts) =>
        {
            var code = form["AuthorizationCode"].ToString();
            // Issued now: for a signed-in account the next call renews the session, which would bind the form below to a user that
            // the confirming request does not have.
            context.RequestServices.GetRequiredService<IAntiforgery>().GetAndStoreTokens(context);
            var result = await accounts.BeginMfaEnrollmentAsync(code.Length == 0 ? null : code, context.RequestAborted);
            return result.Match(
                enrollment => Render(context, Screen(context, "mfa-confirm", MfaConfirm) with
                {
                    SharedKey = enrollment.SharedKey, AuthenticatorUri = enrollment.AuthenticatorUri
                }),
                _ => Page(context, "mfa-start", Mfa, "enrollment-failed"));
        });
        Post<IIamAccountSelfService>(endpoints, MfaConfirm, async (context, form, accounts) =>
        {
            var result = await accounts.CompleteMfaEnrollmentAsync(form["Code"].ToString(), context.RequestAborted);
            return result.Match(
                codes => Render(context, Screen(context, "recovery-codes") with { RecoveryCodes = codes }),
                _ => Page(context, "mfa-confirm", MfaConfirm, "code-not-accepted"));
        });
        return endpoints;
    }

    // The sign-out page is HTML inside NEvo.Iam.Identity today. This endpoint comes before it with the same rules, so the login theme
    // covers it too. As a product, the library hands the page to the renderer and this method goes away.
    private static void MapLogout(IEndpointRouteBuilder endpoints)
        => endpoints.MapMethods(Logout, [HttpMethods.Get, HttpMethods.Post], async (HttpContext context) =>
        {
            var antiforgery = context.RequestServices.GetRequiredService<IAntiforgery>();
            if (await IsAskedByTheUserAsync(context)
                || (HttpMethods.IsPost(context.Request.Method) && await antiforgery.IsRequestValidAsync(context)))
            {
                await context.SignOutAsync(IdentityConstants.ApplicationScheme);
                return Results.SignOut(new AuthenticationProperties { RedirectUri = "/" }, [OpenIddictServerAspNetCoreDefaults.AuthenticationScheme]);
            }

            // Another site may have sent the browser here, so this one asks. The request goes along, so the user returns to the application.
            var tokens = antiforgery.GetAndStoreTokens(context);
            var request = context.Request.HasFormContentType
                ? context.Request.Form.Select(p => (p.Key, p.Value.ToString()))
                : context.Request.Query.Select(p => (p.Key, p.Value.ToString()));
            return Render(context, Screen(context, "logout", Logout, [.. request.Where(p => p.Key != tokens.FormFieldName)]));
        }).WithOrder(-1).ExcludeFromDescription();

    // An application sends the ID token of its user as id_token_hint, and OpenIddict has validated it by now. Another site has no such
    // token, so a hint of the signed-in user needs no confirmation (OpenID Connect RP-Initiated Logout, section 2). Nobody to sign out
    // needs none either.
    private static async Task<bool> IsAskedByTheUserAsync(HttpContext context)
    {
        var session = await context.AuthenticateAsync(IdentityConstants.ApplicationScheme);
        if (!session.Succeeded)
            return true;
        var hint = await context.AuthenticateAsync(OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
        var user = context.RequestServices.GetRequiredService<UserManager<IamUser>>().GetUserId(session.Principal);
        return user is not null && hint.Principal?.FindFirst(OpenIddictConstants.Claims.Subject)?.Value == user;
    }

    private static void Get(IEndpointRouteBuilder endpoints, string path, Func<HttpContext, IResult> page)
        => endpoints.MapGet(path, page).ExcludeFromDescription();

    private static void Post<TService>(
        IEndpointRouteBuilder endpoints, string path, Func<HttpContext, IFormCollection, TService, Task<IResult>> handle) where TService : notnull
        => endpoints.MapPost(path, async (HttpContext context) =>
        {
            if (!await context.RequestServices.GetRequiredService<IAntiforgery>().IsRequestValidAsync(context))
                return Results.BadRequest();
            var form = await context.Request.ReadFormAsync(context.RequestAborted);
            return await handle(context, form, context.RequestServices.GetRequiredService<TService>());
        }).ExcludeFromDescription();

    private static IResult Page(HttpContext context, string kind, string? action = null, string? error = null, string? returnUrl = null)
        => Render(context, Screen(context, kind, action, returnUrl is null ? [] : [("ReturnUrl", returnUrl)]) with { Error = error });

    // The address names a client id; only the name of a registered client is shown.
    private static async Task<IResult> LoginPageAsync(HttpContext context, string returnUrl, string? error = null)
    {
        var clients = context.RequestServices.GetRequiredService<IOpenIddictApplicationManager>();
        var query = QueryHelpers.ParseQuery(returnUrl[Math.Max(returnUrl.IndexOf('?', StringComparison.Ordinal), 0)..]);
        var client = query.TryGetValue(OpenIddictConstants.Parameters.ClientId, out var id) && id.ToString() is { Length: > 0 } clientId
            ? await clients.FindByClientIdAsync(clientId, context.RequestAborted)
            : null;
        return Render(context, Screen(context, "login", Login, ("ReturnUrl", returnUrl)) with
        {
            Error = error,
            Application = client is null ? null : await clients.GetDisplayNameAsync(client, context.RequestAborted)
        });
    }

    private static IResult ResetPage(HttpContext context, string userId, string token, string? error = null)
    {
        var policy = context.RequestServices.GetRequiredService<IOptions<IdentityOptions>>().Value.Password;
        return Render(context, Screen(context, "reset-password", ResetPassword, [("UserId", userId), ("Token", token)]) with
        {
            Error = error,
            PasswordRules = new(policy.RequiredLength, policy.RequireUppercase, policy.RequireLowercase, policy.RequireDigit, policy.RequireNonAlphanumeric)
        });
    }

    private static IResult Render(HttpContext context, LoginScreen screen)
        => context.RequestServices.GetRequiredService<ILoginScreenRenderer>().Render(context, screen);

    private static LoginScreen Screen(HttpContext context, string kind, string? action = null, params (string Name, string Value)[] fields)
    {
        var hidden = fields.ToDictionary(f => f.Name, f => f.Value);
        if (action is not null)
        {
            var tokens = context.RequestServices.GetRequiredService<IAntiforgery>().GetAndStoreTokens(context);
            hidden[tokens.FormFieldName] = tokens.RequestToken!;
        }

        string Path(string path) => context.Request.PathBase + path;
        return new LoginScreen(kind)
        {
            Product = context.RequestServices.GetRequiredService<IOptions<LoginUiOptions>>().Value.Product,
            Action = action is null ? null : Path(action),
            Hidden = hidden,
            Links = new LoginLinks(Path(Login), Path(ForgotPassword), Path("/"))
        };
    }

    // Only a path of this host, so the login page is no open redirect.
    private static string ReturnUrl(string? value)
        => value is ['/', ..] and not ['/', '/' or '\\', ..] ? value : "/";
}
