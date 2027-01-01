using LanguageExt;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using NEvo.Audit;
using NEvo.Authorization;
using NEvo.Iam;
using NEvo.Iam.Identity;
using NEvo.Transactions;
using OpenIddict.Abstractions;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace NEvo.Booking.Identity.Api;

/// <summary><c>Example:Setup</c>: what an empty identity database needs before anybody can sign in.</summary>
public sealed class IdentitySetupOptions
{
    public const string SectionName = "Example:Setup";

    /// <summary>The account of <c>Iam:Bootstrap:AdministratorSubject</c>. Without a user name no account is created.</summary>
    public AccountSetup Administrator { get; set; } = new();

    /// <summary>First-party clients by client id.</summary>
    public Dictionary<string, ClientSetup> Clients { get; set; } = [];

    public sealed class AccountSetup
    {
        public string? UserName { get; set; }

        public string? Email { get; set; }
    }

    public sealed class ClientSetup
    {
        public string? DisplayName { get; set; }

        /// <summary>A secret makes it a service client (client credentials). Never commit it.</summary>
        public string? Secret { get; set; }

        /// <summary>Redirect URIs make it a public browser client (authorization code with PKCE).</summary>
        public string[] RedirectUris { get; set; } = [];

        public string[] PostLogoutRedirectUris { get; set; } = [];
    }
}

/// <summary>
/// Creates the first administrator's account and the first-party clients from host configuration, once. The IAM bootstrap assigns the
/// administrator role to a subject id but creates no account, and the management API needs an administrator and a client, so an empty
/// database could otherwise not be used. The account has <b>no password</b>: its owner sets one with "Forgot your password?". What
/// exists already is never changed. Everything else (accounts, clients, secrets) is managed through <c>/api/iam</c>.
/// </summary>
internal sealed class IdentitySetup(
    IServiceProvider services, IOptions<IdentitySetupOptions> options, ILogger<IdentitySetup> logger) : IHostedService
{
    private const string Operation = "example.identity-setup";
    private static readonly TransactionPolicy Policy = new(StoreKey: IamPersistence.StoreKey);

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await using var scope = services.CreateAsyncScope();
        using var identity = scope.ServiceProvider.GetRequiredService<IExecutionIdentityScope>()
            .Begin(ExecutionIdentity.System("example-identity-setup"));
        var audited = scope.ServiceProvider.GetRequiredService<IAuditedExecutor>();

        if (options.Value.Administrator.UserName is { Length: > 0 })
        {
            var adminResult = await audited.ExecuteAsync<FirstAdministrator, Unit>(
                Operation, Policy, (first, token) => first.CreateAsync(token), cancellationToken);
            EnsureSucceeded(adminResult);
        }

        foreach (var (clientId, client) in options.Value.Clients)
        {
            if (client.Secret is not { Length: > 0 } && client.RedirectUris.Length == 0)
            {
                logger.LogInformation("Client {ClientId} is not registered: configure {Section}:Clients:{ClientId}:Secret.",
                    clientId, IdentitySetupOptions.SectionName, clientId);
            }
            else
            {
                var clientResult = await audited.ExecuteAsync<FirstPartyClient, Unit>(
                    Operation, Policy, (registration, token) => registration.RegisterAsync(clientId, client, token), cancellationToken);
                EnsureSucceeded(clientResult);
            }
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    private static void EnsureSucceeded(Either<Exception, Unit> result)
        => result.IfLeft(error => throw new InvalidOperationException("The identity setup failed; the host does not start.", error));
}

internal sealed class FirstAdministrator(
    UserManager<IamUser> users,
    IAuditLog audit,
    IOptions<IdentitySetupOptions> options,
    IOptions<IamOptions> iam,
    ILogger<FirstAdministrator> logger)
{
    public async Task<Either<Exception, Unit>> CreateAsync(CancellationToken cancellationToken)
    {
        var setup = options.Value.Administrator;
        var subject = Principal.ParseKey(iam.Value.BootstrapAdministratorSubject
            ?? throw new InvalidOperationException($"{IdentitySetupOptions.SectionName}:Administrator needs Iam:Bootstrap:AdministratorSubject."));
        if (subject.Kind != PrincipalKind.User)
            throw new InvalidOperationException("Iam:Bootstrap:AdministratorSubject must be a user (user:<account id>).");

        if (await users.FindByIdAsync(subject.Id) is not null)
            return Unit.Default;

        var created = await users.CreateAsync(new IamUser(setup.UserName!) { Id = subject.Id, Email = setup.Email });
        if (!created.Succeeded)
            throw new InvalidOperationException($"The administrator account was not created: {string.Join(", ", created.Errors.Select(e => e.Code))}.");

        audit.Record(new AuditEvent("example.administrator-account-created", subject.ToKey()));
        logger.LogInformation("Created the account {UserName} without a password; set one at {Page}.", setup.UserName, IamLoginPaths.ForgotPassword);
        return Unit.Default;
    }
}

internal sealed class FirstPartyClient(IOpenIddictApplicationManager applications, IAuditLog audit)
{
    public async Task<Either<Exception, Unit>> RegisterAsync(
        string clientId, IdentitySetupOptions.ClientSetup setup, CancellationToken cancellationToken)
    {
        if (await applications.FindByClientIdAsync(clientId, cancellationToken) is not null)
            return Unit.Default;

        var confidential = setup.Secret is { Length: > 0 };
        if (confidential && setup.RedirectUris.Length > 0)
            throw new InvalidOperationException($"Client '{clientId}' has a secret and redirect URIs; this setup registers a service or a browser client.");

        var client = new OpenIddictApplicationDescriptor
        {
            ClientId = clientId,
            ClientSecret = confidential ? setup.Secret : null,
            ClientType = confidential ? ClientTypes.Confidential : ClientTypes.Public,
            ConsentType = ConsentTypes.Implicit, // a trusted first-party client: the host lists its URIs in TrustedRedirectUris
            DisplayName = setup.DisplayName ?? clientId
        };
        client.Permissions.Add(Permissions.Endpoints.Token);
        if (confidential)
        {
            client.Permissions.Add(Permissions.GrantTypes.ClientCredentials);
        }
        else
        {
            client.RedirectUris.UnionWith(setup.RedirectUris.Select(uri => new Uri(uri)));
            client.PostLogoutRedirectUris.UnionWith(setup.PostLogoutRedirectUris.Select(uri => new Uri(uri)));
            client.Permissions.Add(Permissions.Endpoints.Authorization);
            client.Permissions.Add(Permissions.Endpoints.EndSession);
            client.Permissions.Add(Permissions.GrantTypes.AuthorizationCode);
            client.Permissions.Add(Permissions.ResponseTypes.Code);
            client.Requirements.Add(Requirements.Features.ProofKeyForCodeExchange);
        }

        await applications.CreateAsync(client, cancellationToken);
        audit.Record(new AuditEvent("example.client-registered", clientId));
        return Unit.Default;
    }
}
