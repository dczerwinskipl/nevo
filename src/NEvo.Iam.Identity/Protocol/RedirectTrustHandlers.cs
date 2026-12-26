using Microsoft.Extensions.Logging;
using OpenIddict.Abstractions;
using OpenIddict.Server;
using static OpenIddict.Abstractions.OpenIddictConstants;
using static OpenIddict.Server.OpenIddictServerEvents;

namespace NEvo.Iam.Identity.Protocol;

// Validation handlers, not endpoint code: OpenIddict answers a rejection here itself, with 400, while a Forbid of an endpoint
// is sent to the client's URI (architecture §7f). A refusal is only logged: anonymous requests can cause it.

/// <summary>
/// Refuses an authorization request of a client with an untrusted redirect URI. It runs right after OpenIddict checked that the
/// requested URI is registered.
/// </summary>
internal sealed class RedirectTrustAuthorizationHandler(
    RedirectTrust trust, IOpenIddictApplicationManager applications, ILogger<RedirectTrust> logger)
    : IOpenIddictServerHandler<ValidateAuthorizationRequestContext>
{
    public static OpenIddictServerHandlerDescriptor Descriptor { get; }
        = OpenIddictServerHandlerDescriptor.CreateBuilder<ValidateAuthorizationRequestContext>()
            .UseScopedHandler<RedirectTrustAuthorizationHandler>()
            .SetOrder(OpenIddictServerHandlers.Authentication.ValidateClientRedirectUri.Descriptor.Order + 500)
            .Build();

    public async ValueTask HandleAsync(ValidateAuthorizationRequestContext context)
    {
        var application = context.ClientId is null
            ? null
            : await applications.FindByClientIdAsync(context.ClientId, context.CancellationToken);
        if (application is not null && await trust.TrustsRedirectUrisAsync(applications, application, context.CancellationToken))
            return;

        logger.LogWarning("Authorization refused: client {ClientId} has a redirect URI the host does not trust.", context.ClientId);
        context.Reject(Errors.InvalidRequest, "The client has a redirect URI that this server does not trust.");
    }
}

/// <summary>
/// Refuses an end-session request for an untrusted post-logout URI. It runs right after OpenIddict checked that the requested
/// URI is registered. Without a client id the URI must be trusted for every client that registered it.
/// </summary>
internal sealed class RedirectTrustEndSessionHandler(
    RedirectTrust trust, IOpenIddictApplicationManager applications, ILogger<RedirectTrust> logger)
    : IOpenIddictServerHandler<ValidateEndSessionRequestContext>
{
    public static OpenIddictServerHandlerDescriptor Descriptor { get; }
        = OpenIddictServerHandlerDescriptor.CreateBuilder<ValidateEndSessionRequestContext>()
            .UseScopedHandler<RedirectTrustEndSessionHandler>()
            .SetOrder(OpenIddictServerHandlers.Session.ValidateClientPostLogoutRedirectUri.Descriptor.Order + 500)
            .Build();

    public async ValueTask HandleAsync(ValidateEndSessionRequestContext context)
    {
        if (context.PostLogoutRedirectUri is not { Length: > 0 } uri)
            return;

        var clients = new List<object>();
        if (context.ClientId is { Length: > 0 } clientId)
        {
            if (await applications.FindByClientIdAsync(clientId, context.CancellationToken) is { } named)
                clients.Add(named);
        }
        else
        {
            await foreach (var registered in applications.FindByPostLogoutRedirectUriAsync(uri, context.CancellationToken))
                clients.Add(registered);
        }

        var trusted = clients.Count > 0;
        var ids = new List<string?>();
        foreach (var client in clients)
        {
            ids.Add(await applications.GetClientIdAsync(client, context.CancellationToken));
            trusted &= trust.IsTrusted(uri, await applications.HasClientTypeAsync(client, ClientTypes.Public, context.CancellationToken));
        }

        if (trusted)
            return;

        logger.LogWarning(
            "End-session refused: the post-logout redirect URI of client {ClientId} is not trusted by the host.", string.Join(", ", ids));
        context.Reject(Errors.InvalidRequest, "This server does not trust the post-logout redirect URI.");
    }
}
