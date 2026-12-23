using LanguageExt;
using NEvo.Audit;
using NEvo.Core;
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
/// authorization check: the management commands that expose it do. Records never carry the secret.
/// </summary>
internal sealed class IamClientRegistrations(IAuditedExecutor executor)
{
    private static readonly TransactionPolicy Policy = new(StoreKey: IamPersistence.StoreKey);

    public Task<Either<Exception, Unit>> RegisterAsync(ClientRegistration client, CancellationToken cancellationToken)
        => Run("iam.clients.register", async (applications, log, token) =>
        {
            await applications.CreateAsync(Describe(client), token);
            log.Record(new AuditEvent("client.registered", client.ClientId, new Dictionary<string, string>
            {
                ["type"] = client.Secret is null ? ClientTypes.Public : ClientTypes.Confidential,
                ["grantTypes"] = string.Join(" ", client.GrantTypes),
                ["redirectUris"] = string.Join(" ", client.RedirectUris)
            }));
        }, cancellationToken);

    public Task<Either<Exception, Unit>> UpdateRedirectUrisAsync(string clientId, IReadOnlyList<Uri> redirectUris, CancellationToken cancellationToken)
        => Run("iam.clients.update-redirect-uris", async (applications, log, token) =>
        {
            var application = await Find(applications, clientId, token);
            var descriptor = new OpenIddictApplicationDescriptor();
            await applications.PopulateAsync(descriptor, application, token);
            descriptor.RedirectUris.Clear();
            descriptor.RedirectUris.UnionWith(redirectUris);
            await applications.UpdateAsync(application, descriptor, token);
            log.Record(new AuditEvent("client.redirect-uris-changed", clientId,
                new Dictionary<string, string> { ["redirectUris"] = string.Join(" ", redirectUris) }));
        }, cancellationToken);

    public Task<Either<Exception, Unit>> RotateSecretAsync(string clientId, string secret, CancellationToken cancellationToken)
        => Run("iam.clients.rotate-secret", async (applications, log, token) =>
        {
            var application = await Find(applications, clientId, token);
            await applications.UpdateAsync(application, secret, token);
            log.Record(new AuditEvent("client.secret-rotated", clientId));
        }, cancellationToken);

    private Task<Either<Exception, Unit>> Run(
        string operation, Func<IOpenIddictApplicationManager, IAuditLog, CancellationToken, Task> work, CancellationToken cancellationToken)
        => executor.ExecuteAsync<Services, Unit>(operation, Policy, async (inner, token) =>
        {
            await work(inner.Applications, inner.Log, token);
            return Unit.Default;
        }, cancellationToken);

    private static async Task<object> Find(IOpenIddictApplicationManager applications, string clientId, CancellationToken cancellationToken)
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

    /// <summary>The scoped services of one operation, resolved from the scope the transaction engine chose.</summary>
    internal sealed record Services(IOpenIddictApplicationManager Applications, IAuditLog Log);

    internal sealed class ClientNotRegisteredException(string clientId)
        : InvalidOperationException($"Client '{clientId}' is not registered.");
}
