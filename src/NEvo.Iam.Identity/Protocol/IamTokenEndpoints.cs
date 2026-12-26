using System.Security.Claims;
using Microsoft.AspNetCore;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;
using Microsoft.IdentityModel.Tokens;
using NEvo.Iam.Identity.Accounts;
using NEvo.Iam.Identity.Login;
using OpenIddict.Abstractions;
using OpenIddict.Server.AspNetCore;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace NEvo.Iam.Identity.Protocol;

/// <summary>
/// The passthrough endpoints of the OpenIddict server. Access tokens identify the principal and carry no roles or permissions:
/// authorization is resolved by the resource server.
/// </summary>
internal static class IamTokenEndpoints
{
    internal const string PrincipalKindClaim = "principal_kind";

    private const string Scheme = OpenIddictServerAspNetCoreDefaults.AuthenticationScheme;

    public static async Task<IResult> TokenAsync(HttpContext context)
    {
        var request = Request(context);

        // OpenIddict has authenticated the client and validated the grant before the request reaches this endpoint.
        if (request.IsClientCredentialsGrantType())
        {
            var identity = NewIdentity();
            identity.SetClaim(Claims.Subject, request.ClientId);
            identity.SetClaim(PrincipalKindClaim, "service");
            return SignIn(context, identity, request.GetScopes());
        }

        if (request.IsAuthorizationCodeGrantType() || request.IsRefreshTokenGrantType())
        {
            // A client the host no longer trusts with all its redirect URIs gets no further token.
            if (!await TrustsClientAsync(context, request.ClientId))
                return Forbid(Errors.InvalidGrant, "The client has a redirect URI that this server does not trust.");

            var stored = (await context.AuthenticateAsync(Scheme)).Principal;
            var userManager = context.RequestServices.GetRequiredService<UserManager<IamUser>>();
            var signInManager = context.RequestServices.GetRequiredService<SignInManager<IamUser>>();

            var subject = stored?.GetClaim(Claims.Subject);
            var user = subject is null ? null : await userManager.FindByIdAsync(subject);
            var stamp = stored?.GetClaim(userManager.Options.ClaimsIdentity.SecurityStampClaimType);
            if (stored is null || user is null || user.IsDeactivated
                || !await signInManager.ValidateSecurityStampAsync(user, stamp)
                || !await signInManager.CanSignInAsync(user)
                || (!IamMfaRule.Proved(stored) && await RequiresMfaAsync(context, user)))
            {
                return Forbid(Errors.InvalidGrant, "The account can no longer obtain tokens.");
            }

            // The stored claims keep the authorization and the presenters, so reuse of a token revokes its whole chain.
            var identity = NewIdentity(stored.Claims);
            identity.SetClaim(Claims.Name, user.UserName);
            return SignIn(context, identity, stored.GetScopes());
        }

        return Forbid(Errors.UnsupportedGrantType, "The grant type is not supported.");
    }

    public static async Task<IResult> AuthorizeAsync(HttpContext context)
    {
        var request = Request(context);
        var userManager = context.RequestServices.GetRequiredService<UserManager<IamUser>>();
        var signInManager = context.RequestServices.GetRequiredService<SignInManager<IamUser>>();

        // The application scheme only: the two-factor challenge authenticates nothing.
        var session = await context.AuthenticateAsync(IdentityConstants.ApplicationScheme);
        var user = session.Succeeded ? await signInManager.ValidateSecurityStampAsync(session.Principal) : null;
        if (user is { IsDeactivated: true })
            user = null;

        // A session obtained without a second factor gets no token once the account needs one.
        var usedMfa = session.Principal is not null && IamMfaRule.Proved(session.Principal);
        if (user is not null && !usedMfa && await RequiresMfaAsync(context, user))
            user = null;

        var forceSignIn = request.HasPromptValue(PromptValues.Login);
        if (user is null || forceSignIn)
        {
            if (request.HasPromptValue(PromptValues.None))
                return Forbid(Errors.LoginRequired, "The user is not signed in.");

            var parameters = RequestParameters(context).Where(p => p.Key != OpenIddictConstants.Parameters.Prompt).ToList();
            return Results.Challenge(
                new AuthenticationProperties { RedirectUri = context.Request.PathBase + context.Request.Path + QueryString.Create(parameters) },
                [IdentityConstants.ApplicationScheme]);
        }

        // There is no consent page in this delivery: only clients registered with implicit consent are served.
        var applications = context.RequestServices.GetRequiredService<IOpenIddictApplicationManager>();
        var application = await applications.FindByClientIdAsync(request.ClientId!, context.RequestAborted);
        if (application is null || !await applications.HasConsentTypeAsync(application, ConsentTypes.Implicit, context.RequestAborted))
            return Forbid(Errors.ConsentRequired, "The client needs consent, which this server does not collect.");

        var identity = NewIdentity();
        identity.SetClaim(Claims.Subject, user.Id);
        identity.SetClaim(Claims.Name, user.UserName);
        identity.SetClaim(PrincipalKindClaim, "user");
        identity.SetClaim(userManager.Options.ClaimsIdentity.SecurityStampClaimType, await userManager.GetSecurityStampAsync(user));
        if (usedMfa)
            identity.SetClaim(IamMfaRule.Claim, IamMfaRule.Mfa);
        return SignIn(context, identity, request.GetScopes());
    }

    /// <summary>
    /// Ends the session when its user asked for it: with the confirmation form, or through an application that sends the user's ID
    /// token. Any other request only shows the form, so another site cannot sign the user out.
    /// </summary>
    public static async Task<IResult> LogoutAsync(HttpContext context, IAntiforgery antiforgery, LoginScreens screens)
    {
        if (await IsAskedByTheUserAsync(context)
            || (HttpMethods.IsPost(context.Request.Method) && await antiforgery.IsRequestValidAsync(context)))
        {
            await context.SignOutAsync(IdentityConstants.ApplicationScheme);
            return Results.SignOut(new AuthenticationProperties { RedirectUri = context.Request.PathBase + "/" }, [Scheme]);
        }

        // The request goes along, so the user returns to the application.
        var tokenField = antiforgery.GetAndStoreTokens(context).FormFieldName;
        var request = RequestParameters(context).Where(p => p.Key != tokenField).Select(p => (p.Key, p.Value.ToString()));
        return await screens.RenderAsync(context, screens.Create(context, LoginScreenKind.Logout, IamIdentityEndpoints.Logout, fields: [.. request]));
    }

    // OpenIddict has validated id_token_hint by now, and another site has no ID token of this user, so a hint of the signed-in user
    // needs no confirmation (OpenID Connect RP-Initiated Logout 1.0, section 2). Without a session there is nobody to sign out.
    private static async Task<bool> IsAskedByTheUserAsync(HttpContext context)
    {
        var session = await context.AuthenticateAsync(IdentityConstants.ApplicationScheme);
        if (!session.Succeeded)
            return true;

        var user = context.RequestServices.GetRequiredService<UserManager<IamUser>>().GetUserId(session.Principal);
        var hint = await context.AuthenticateAsync(Scheme);
        return user is not null && hint.Principal?.GetClaim(Claims.Subject) == user;
    }

    private static async Task<bool> TrustsClientAsync(HttpContext context, string? clientId)
    {
        var applications = context.RequestServices.GetRequiredService<IOpenIddictApplicationManager>();
        var application = clientId is null ? null : await applications.FindByClientIdAsync(clientId, context.RequestAborted);
        if (application is not null && await context.RequestServices.GetRequiredService<RedirectTrust>()
                .TrustsRedirectUrisAsync(applications, application, context.RequestAborted))
        {
            return true;
        }

        context.RequestServices.GetRequiredService<ILogger<RedirectTrust>>()
            .LogWarning("Token refused: client {ClientId} has a redirect URI the host does not trust.", clientId);
        return false;
    }

    private static async Task<bool> RequiresMfaAsync(HttpContext context, IamUser user)
    {
        var contexts = context.RequestServices.GetRequiredService<IDbContextFactory<IamDbContext>>();
        await using var db = await contexts.CreateDbContextAsync(context.RequestAborted);
        return await context.RequestServices.GetRequiredService<IamMfaRequirement>().AppliesAsync(db, user.Id, context.RequestAborted);
    }

    private static IEnumerable<KeyValuePair<string, StringValues>> RequestParameters(HttpContext context)
        => context.Request.HasFormContentType ? context.Request.Form : context.Request.Query;

    private static OpenIddictRequest Request(HttpContext context)
        => context.GetOpenIddictServerRequest()
           ?? throw new InvalidOperationException("The request is not an OpenIddict server request; is UseAuthentication() in the pipeline?");

    private static ClaimsIdentity NewIdentity(IEnumerable<Claim>? claims = null)
        => new(claims, TokenValidationParameters.DefaultAuthenticationType, Claims.Name, Claims.Role);

    private static IResult SignIn(HttpContext context, ClaimsIdentity identity, IEnumerable<string> scopes)
    {
        var registration = context.RequestServices.GetRequiredService<IamIdentityRegistration>();
        var options = context.RequestServices.GetRequiredService<IOptions<IamIdentityOptions>>().Value;

        identity.SetScopes(scopes);
        var resources = identity.GetScopes()
            .SelectMany(scope => registration.Scopes.TryGetValue(scope, out var declared) ? declared : [])
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        identity.SetResources(resources.Length > 0 ? resources : [options.Audience]);

        // Anything without a destination (the security stamp) stays in the code and the refresh token.
        identity.SetDestinations(claim => claim.Type is Claims.Subject or Claims.Name or PrincipalKindClaim or IamMfaRule.Claim
            ? [Destinations.AccessToken]
            : []);
        return Results.SignIn(new ClaimsPrincipal(identity), properties: null, Scheme);
    }

    private static IResult Forbid(string error, string description)
        => Results.Forbid(
            new AuthenticationProperties(new Dictionary<string, string?>
            {
                [OpenIddictServerAspNetCoreConstants.Properties.Error] = error,
                [OpenIddictServerAspNetCoreConstants.Properties.ErrorDescription] = description
            }),
            [Scheme]);
}
