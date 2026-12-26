using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using OpenIddict.Abstractions;

namespace NEvo.Iam.Identity.Login;

/// <summary>
/// The login pages over <see cref="IIamSignInService"/> and <see cref="IIamAccountSelfService"/>. Every POST needs an antiforgery
/// token, and every failure of a sign-in looks the same.
/// </summary>
internal static class LoginEndpoints
{
    public static void Map(IEndpointRouteBuilder endpoints)
    {
        MapSignIn(endpoints);
        MapPasswordReset(endpoints);
        MapMfaEnrollment(endpoints);
    }

    private const string ResetLinkInvalid = "reset-link-invalid";

    private static void MapSignIn(IEndpointRouteBuilder endpoints)
    {
        Get(endpoints, IamLoginPaths.Login, (context, screens) => LoginPageAsync(context, screens, IamReturnUrl.Of(context)));
        Post<IIamSignInService>(endpoints, IamLoginPaths.Login, async (context, form, screens, signIn) =>
        {
            var returnUrl = IamReturnUrl.Of(form);
            var result = await signIn.PasswordSignInAsync(
                form["UserName"].ToString(), form["Password"].ToString(), persistent: false, context.RequestAborted);
            return result.Match(outcome => outcome, _ => IamSignInResult.Failed) switch
            {
                IamSignInResult.Succeeded => Results.LocalRedirect(returnUrl),
                IamSignInResult.RequiresTwoFactor => await TwoFactorPageAsync(context, screens, returnUrl),
                IamSignInResult.MfaEnrollmentRequired => Results.LocalRedirect(IamReturnUrl.AddTo("~" + IamLoginPaths.Mfa, returnUrl)),
                _ => await LoginPageAsync(context, screens, returnUrl, SignInFailed)
            };
        });

        Post<IIamSignInService>(endpoints, IamLoginPaths.TwoFactor, async (context, form, screens, signIn) =>
        {
            var returnUrl = IamReturnUrl.Of(form);
            var result = await signIn.TwoFactorSignInAsync(form["Code"].ToString(), persistent: false, context.RequestAborted);
            if (result.Match(outcome => outcome == IamSignInResult.Succeeded, _ => false))
                return Results.LocalRedirect(returnUrl);

            // Stay on the second step only while its challenge is valid.
            var challenge = await context.AuthenticateAsync(IdentityConstants.TwoFactorUserIdScheme);
            return challenge.Succeeded
                ? await TwoFactorPageAsync(context, screens, returnUrl, SignInFailed)
                : await LoginPageAsync(context, screens, returnUrl, SignInFailed);
        });
    }

    private static void MapPasswordReset(IEndpointRouteBuilder endpoints)
    {
        static LoginScreen Forgot(HttpContext context, LoginScreens screens, string returnUrl)
            => screens.Create(context, LoginScreenKind.ForgotPassword, IamLoginPaths.ForgotPassword, returnUrl);

        Get(endpoints, IamLoginPaths.ForgotPassword, (context, screens) => screens.RenderAsync(context, Forgot(context, screens, IamReturnUrl.Of(context))));
        Post<IIamAccountSelfService>(endpoints, IamLoginPaths.ForgotPassword, async (context, form, screens, accounts) =>
        {
            var result = await accounts.RequestPasswordResetAsync(form["UserName"].ToString(), context.RequestAborted);
            var screen = Forgot(context, screens, IamReturnUrl.Of(form));
            return await screens.RenderAsync(context, result.Match(
                _ => screen with { Notice = "reset-sent" },
                _ => screen with { Error = "request-failed" }));
        });

        // Nobody chooses a password first and learns only then that the link does not work. The same answer for an unknown account.
        Get(endpoints, IamLoginPaths.ResetPassword, async (context, screens) =>
        {
            var (userId, token) = (context.Request.Query["userId"].ToString(), context.Request.Query["token"].ToString());
            var users = context.RequestServices.GetRequiredService<UserManager<IamUser>>();
            var works = await users.FindByIdAsync(userId) is { } user && await users.VerifyUserTokenAsync(
                user, users.Options.Tokens.PasswordResetTokenProvider, UserManager<IamUser>.ResetPasswordTokenPurpose, token);
            return await ResetPageAsync(context, screens, userId, token, works ? null : ResetLinkInvalid);
        });
        Post<IIamAccountSelfService>(endpoints, IamLoginPaths.ResetPassword, async (context, form, screens, accounts) =>
        {
            var (userId, token) = (form["UserId"].ToString(), form["Token"].ToString());
            var result = await accounts.ResetPasswordAsync(userId, token, form["Password"].ToString(), context.RequestAborted);
            return await result.Match(
                _ => PasswordChangedAsync(context, screens),
                error => ResetPageAsync(context, screens, userId, token,
                    error is IamAccountOperationException refused && refused.Errors.Contains(nameof(IdentityErrorDescriber.InvalidToken))
                        ? ResetLinkInvalid
                        : "password-not-changed"));
        });
    }

    private static void MapMfaEnrollment(IEndpointRouteBuilder endpoints)
    {
        static LoginScreen Start(HttpContext context, LoginScreens screens, string returnUrl)
            => screens.Create(context, LoginScreenKind.MfaStart, IamLoginPaths.Mfa, returnUrl);
        static LoginScreen Confirm(HttpContext context, LoginScreens screens, string returnUrl)
            => screens.Create(context, LoginScreenKind.MfaConfirm, IamLoginPaths.MfaConfirm, returnUrl);

        Get(endpoints, IamLoginPaths.Mfa, (context, screens) => screens.RenderAsync(context, Start(context, screens, IamReturnUrl.Of(context))));
        Post<IIamAccountSelfService>(endpoints, IamLoginPaths.Mfa, async (context, form, screens, accounts) =>
        {
            var (code, returnUrl) = (form["AuthorizationCode"].ToString(), IamReturnUrl.Of(form));
            // Issued now: for a signed-in account the next call renews the session, which would bind the form below to a user that the
            // confirming request does not have.
            context.RequestServices.GetRequiredService<IAntiforgery>().GetAndStoreTokens(context);
            var result = await accounts.BeginMfaEnrollmentAsync(code.Length == 0 ? null : code, context.RequestAborted);
            return await screens.RenderAsync(context, result.Match(
                enrollment => Confirm(context, screens, returnUrl) with
                {
                    SharedKey = enrollment.SharedKey, AuthenticatorUri = enrollment.AuthenticatorUri
                },
                _ => Start(context, screens, returnUrl) with { Error = "enrollment-failed" }));
        });
        Post<IIamAccountSelfService>(endpoints, IamLoginPaths.MfaConfirm, async (context, form, screens, accounts) =>
        {
            var returnUrl = IamReturnUrl.Of(form);
            var result = await accounts.CompleteMfaEnrollmentAsync(form["Code"].ToString(), context.RequestAborted);
            return await screens.RenderAsync(context, result.Match(
                codes => screens.Create(context, LoginScreenKind.RecoveryCodes, returnUrl: returnUrl) with { RecoveryCodes = codes },
                _ => Confirm(context, screens, returnUrl) with { Error = "code-not-accepted" }));
        });
    }

    private const string SignInFailed = "sign-in-failed";

    private static void Get(IEndpointRouteBuilder endpoints, string path, Func<HttpContext, LoginScreens, Task<IResult>> page)
        => endpoints.MapGet(path, (HttpContext context, LoginScreens screens) => page(context, screens)).ExcludeFromDescription();

    private static void Post<TService>(
        IEndpointRouteBuilder endpoints, string path, Func<HttpContext, IFormCollection, LoginScreens, TService, Task<IResult>> handle)
        where TService : notnull
        => endpoints.MapPost(path, async (HttpContext context, IAntiforgery antiforgery, LoginScreens screens) =>
        {
            if (!await antiforgery.IsRequestValidAsync(context))
                return Results.BadRequest();
            var form = await context.Request.ReadFormAsync(context.RequestAborted);
            return await handle(context, form, screens, context.RequestServices.GetRequiredService<TService>());
        }).ExcludeFromDescription();

    // The address names a client id; only the name of a registered client is shown.
    private static async Task<IResult> LoginPageAsync(HttpContext context, LoginScreens screens, string returnUrl, string? error = null)
    {
        var clients = context.RequestServices.GetRequiredService<IOpenIddictApplicationManager>();
        var query = QueryHelpers.ParseQuery(returnUrl[Math.Max(returnUrl.IndexOf('?', StringComparison.Ordinal), 0)..]);
        var client = query.TryGetValue(OpenIddictConstants.Parameters.ClientId, out var id) && id.ToString() is { Length: > 0 } clientId
            ? await clients.FindByClientIdAsync(clientId, context.RequestAborted)
            : null;
        return await screens.RenderAsync(context, screens.Create(context, LoginScreenKind.Login, IamLoginPaths.Login, returnUrl) with
        {
            Error = error,
            Application = client is null ? null : await clients.GetDisplayNameAsync(client, context.RequestAborted)
        });
    }

    private static Task<IResult> TwoFactorPageAsync(HttpContext context, LoginScreens screens, string returnUrl, string? error = null)
        => screens.RenderAsync(context,
            screens.Create(context, LoginScreenKind.TwoFactor, IamLoginPaths.TwoFactor, returnUrl) with { Error = error });

    private static Task<IResult> ResetPageAsync(HttpContext context, LoginScreens screens, string userId, string token, string? error = null)
    {
        var policy = context.RequestServices.GetRequiredService<IOptions<IdentityOptions>>().Value.Password;
        var screen = screens.Create(context, LoginScreenKind.ResetPassword, IamLoginPaths.ResetPassword, fields: [("UserId", userId), ("Token", token)]);
        return screens.RenderAsync(context, screen with
        {
            Error = error,
            PasswordRules = new(policy.RequiredLength, policy.RequireUppercase, policy.RequireLowercase, policy.RequireDigit, policy.RequireNonAlphanumeric)
        });
    }

    // An administrator may open the link of somebody else: the next sign-in is for the account of the link, not for the one still signed
    // in here. The password is set by now, so a sign-out that could not be recorded does not change the answer, and it still ends the session.
    private static async Task<IResult> PasswordChangedAsync(HttpContext context, LoginScreens screens)
    {
        if ((await context.AuthenticateAsync(IdentityConstants.ApplicationScheme)).Succeeded
            && (await context.RequestServices.GetRequiredService<IIamSignInService>().SignOutAsync(context.RequestAborted)).IsLeft)
        {
            await context.SignOutAsync(IdentityConstants.ApplicationScheme);
        }

        return await screens.RenderAsync(context, screens.Create(context, LoginScreenKind.PasswordChanged));
    }
}
