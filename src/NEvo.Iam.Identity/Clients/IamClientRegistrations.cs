using System.ComponentModel.DataAnnotations;
using LanguageExt;
using NEvo.Audit;
using NEvo.Core;
using NEvo.Iam.Identity.Protocol;
using NEvo.Messaging.Context;
using NEvo.Transactions;
using OpenIddict.Abstractions;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace NEvo.Iam.Identity.Clients;

/// <summary>An OAuth client. A client with a secret is confidential, one without is public.</summary>
internal sealed record ClientRegistration(string ClientId, string DisplayName)
{
    public string? Secret { get; init; }

    public IReadOnlyList<Uri> RedirectUris { get; init; } = [];

    public IReadOnlyList<Uri> PostLogoutRedirectUris { get; init; } = [];

    /// <summary><c>authorization_code</c>, <c>client_credentials</c> and <c>refresh_token</c>.</summary>
    public IReadOnlyList<string> GrantTypes { get; init; } = [];

    public IReadOnlyList<string> Scopes { get; init; } = [];
}

/// <summary>
/// Client registration and security-sensitive client changes, each one an audited operation on the IAM store. It performs no
/// authorization check: the management commands, which run <see cref="IamClientWrites"/> inside their own operation, do. Records
/// never carry the secret.
/// </summary>
internal sealed class IamClientRegistrations(IAuditedExecutor executor)
{
    private static readonly TransactionPolicy Policy = new(StoreKey: IamPersistence.StoreKey);

    public Task<Either<Exception, Unit>> RegisterAsync(ClientRegistration client, CancellationToken cancellationToken)
        => Run("iam.clients.register", (writes, token) => writes.RegisterAsync(client, token), cancellationToken);

    public Task<Either<Exception, Unit>> UpdateRedirectUrisAsync(string clientId, IReadOnlyList<Uri> redirectUris, CancellationToken cancellationToken)
        => Run("iam.clients.update-redirect-uris", (writes, token) => writes.UpdateRedirectUrisAsync(clientId, redirectUris, token), cancellationToken);

    public Task<Either<Exception, Unit>> RotateSecretAsync(string clientId, string secret, CancellationToken cancellationToken)
        => Run("iam.clients.rotate-secret", (writes, token) => writes.RotateSecretAsync(clientId, secret, token), cancellationToken);

    private Task<Either<Exception, Unit>> Run(
        string operation, Func<IamClientWrites, CancellationToken, Task> work, CancellationToken cancellationToken)
        => executor.ExecuteAsync<IamClientWrites, Unit>(operation, Policy, async (writes, token) =>
        {
            await work(writes, token);
            return Unit.Default;
        }, cancellationToken);
}

/// <summary>The client changes and their audit events, inside the caller's audited operation.</summary>
internal sealed class IamClientWrites(IOpenIddictApplicationManager applications, IAuditLog log, RedirectTrust trust)
{
    public async Task RegisterAsync(ClientRegistration client, CancellationToken cancellationToken)
    {
        var descriptor = Describe(client);
        RequireTrusted(client.RedirectUris.Concat(client.PostLogoutRedirectUris), client.Secret is null);
        await applications.CreateAsync(descriptor, cancellationToken);
        log.Record(new AuditEvent("client.registered", client.ClientId, new Dictionary<string, string>
        {
            ["type"] = client.Secret is null ? ClientTypes.Public : ClientTypes.Confidential,
            ["grantTypes"] = string.Join(" ", client.GrantTypes),
            ["redirectUris"] = string.Join(" ", client.RedirectUris)
        }));
    }

    public async Task UpdateRedirectUrisAsync(string clientId, IReadOnlyList<Uri> redirectUris, CancellationToken cancellationToken)
    {
        var application = await Find(clientId, cancellationToken);
        RequireTrusted(redirectUris, await applications.HasClientTypeAsync(application, ClientTypes.Public, cancellationToken));
        var descriptor = new OpenIddictApplicationDescriptor();
        await applications.PopulateAsync(descriptor, application, cancellationToken);
        descriptor.RedirectUris.Clear();
        descriptor.RedirectUris.UnionWith(redirectUris);
        await applications.UpdateAsync(application, descriptor, cancellationToken);
        log.Record(new AuditEvent("client.redirect-uris-changed", clientId,
            new Dictionary<string, string> { ["redirectUris"] = string.Join(" ", redirectUris) }));
    }

    public async Task RotateSecretAsync(string clientId, string secret, CancellationToken cancellationToken)
    {
        await applications.UpdateAsync(await Find(clientId, cancellationToken), secret, cancellationToken);
        log.Record(new AuditEvent("client.secret-rotated", clientId));
    }

    /// <summary>Deletes the client with its authorizations and tokens.</summary>
    public async Task DeleteAsync(string clientId, CancellationToken cancellationToken)
    {
        await applications.DeleteAsync(await Find(clientId, cancellationToken), cancellationToken);
        log.Record(new AuditEvent("client.deleted", clientId));
    }

    // Here, so that no path that writes a client misses the host's policy.
    private void RequireTrusted(IEnumerable<Uri> uris, bool publicClient)
    {
        if (uris.FirstOrDefault(uri => !trust.IsTrusted(uri.OriginalString, publicClient)) is { } untrusted)
            throw new RedirectNotTrustedException(untrusted.OriginalString);
    }

    private async Task<object> Find(string clientId, CancellationToken cancellationToken)
        => await applications.FindByClientIdAsync(clientId, cancellationToken)
           ?? throw new ClientNotRegisteredException(clientId);

    private static OpenIddictApplicationDescriptor Describe(ClientRegistration client)
    {
        Check.Null(client);
        var descriptor = new OpenIddictApplicationDescriptor
        {
            ClientId = client.ClientId,
            ClientSecret = client.Secret,
            ClientType = client.Secret is null ? ClientTypes.Public : ClientTypes.Confidential,
            ConsentType = ConsentTypes.Implicit,
            DisplayName = client.DisplayName
        };
        descriptor.RedirectUris.UnionWith(client.RedirectUris);
        descriptor.PostLogoutRedirectUris.UnionWith(client.PostLogoutRedirectUris);

        foreach (var grantType in client.GrantTypes)
        {
            descriptor.Permissions.Add(Permissions.Prefixes.GrantType + grantType);
            if (grantType == GrantTypes.AuthorizationCode)
            {
                descriptor.Permissions.Add(Permissions.Endpoints.Authorization);
                descriptor.Permissions.Add(Permissions.Endpoints.EndSession);
                descriptor.Permissions.Add(Permissions.ResponseTypes.Code);
                descriptor.Requirements.Add(Requirements.Features.ProofKeyForCodeExchange);
            }
        }

        if (client.GrantTypes.Count > 0)
        {
            descriptor.Permissions.Add(Permissions.Endpoints.Token);
            descriptor.Permissions.Add(Permissions.Endpoints.Revocation);
            // Only a client that can authenticate may introspect.
            if (client.Secret is not null)
                descriptor.Permissions.Add(Permissions.Endpoints.Introspection);
        }

        descriptor.Permissions.UnionWith(client.Scopes.Select(scope => Permissions.Prefixes.Scope + scope));
        return descriptor;
    }

    internal sealed class ClientNotRegisteredException(string clientId)
        : ResourceNotFoundException($"Client '{clientId}' is not registered.");

    /// <summary>A validation failure with its own audit reason.</summary>
    internal sealed class RedirectNotTrustedException(string uri)
        : ValidationException($"The redirect URI '{uri}' is not trusted by this host (Iam:Identity:TrustedRedirectUris)."), IAuditReasonCode
    {
        public string AuditReasonCode => "redirect-not-trusted";
    }
}
