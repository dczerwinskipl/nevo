using LanguageExt;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using NEvo.Audit;
using NEvo.Authorization;
using NEvo.Iam;
using NEvo.Iam.Identity;
using NEvo.Transactions;
using OpenIddict.Abstractions;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace NEvo.IamConsole.Host;

internal static class ConsoleSetupExtensions
{
    public static IServiceCollection AddConsoleSetup(this IServiceCollection services)
    {
        services.TryAddScoped<ConsoleIdentitySetup>();
        services.AddHostedService<ExampleSetup>();
        return services;
    }
}

/// <summary>
/// Creates the first administrator account and the console client on an empty database. In Development it also keeps
/// <c>admin</c>'s password unlocked and updates the console client's configured redirect addresses on start.
/// </summary>
internal sealed class ExampleSetup(IServiceProvider services) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await using var scope = services.CreateAsyncScope();
        using var identity = scope.ServiceProvider.GetRequiredService<IExecutionIdentityScope>()
            .Begin(ExecutionIdentity.System("example-setup"));
        var result = await scope.ServiceProvider.GetRequiredService<IAuditedExecutor>().ExecuteAsync<ConsoleIdentitySetup, Unit>(
            "example.console-setup", new TransactionPolicy(StoreKey: IamPersistence.StoreKey),
            (setup, token) => setup.RunAsync(token), cancellationToken);
        result.IfLeft(error => throw new InvalidOperationException("The setup of the example failed.", error));
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}

internal sealed class ConsoleIdentitySetup(
    UserManager<IamUser> users,
    IOpenIddictApplicationManager clients,
    IAuditLog audit,
    IConfiguration configuration,
    IOptions<IamOptions> iam,
    IHostEnvironment environment,
    ILogger<ConsoleIdentitySetup> logger)
{
    private const string ConsoleClientId = "iam-admin";

    public async Task<Either<Exception, Unit>> RunAsync(CancellationToken cancellationToken)
    {
        await EnsureAdministratorAsync();
        await EnsureConsoleClientAsync(cancellationToken);

        if (environment.IsDevelopment() && configuration["Example:AdminPassword"] is { Length: > 0 } password)
            await SetDevelopmentPasswordAsync(password);

        return Unit.Default;
    }

    private async Task EnsureAdministratorAsync()
    {
        var userName = configuration["Example:Setup:Administrator:UserName"];
        if (string.IsNullOrEmpty(userName))
            return;

        var subject = Principal.ParseKey(iam.Value.BootstrapAdministratorSubject
            ?? throw new InvalidOperationException("Example:Setup:Administrator needs Iam:Bootstrap:AdministratorSubject."));
        if (subject.Kind != PrincipalKind.User)
            throw new InvalidOperationException("Iam:Bootstrap:AdministratorSubject must be a user (user:<account id>).");

        if (await users.FindByIdAsync(subject.Id) is not null)
            return;

        var email = configuration["Example:Setup:Administrator:Email"];
        Ensure(await users.CreateAsync(new IamUser(userName) { Id = subject.Id, Email = email }));
        audit.Record(new AuditEvent("example.administrator-account-created", subject.ToKey()));
        logger.LogInformation("Created the account {UserName} without a password; set one at {Page}.", userName, IamLoginPaths.ForgotPassword);
    }

    private async Task EnsureConsoleClientAsync(CancellationToken cancellationToken)
    {
        var section = configuration.GetSection($"Example:Setup:Clients:{ConsoleClientId}");
        var redirects = ConfiguredUris(section, "RedirectUris");
        var postLogout = ConfiguredUris(section, "PostLogoutRedirectUris");
        if (redirects.Length == 0)
            return;

        var existing = await clients.FindByClientIdAsync(ConsoleClientId, cancellationToken);
        if (existing is null)
        {
            var descriptor = new OpenIddictApplicationDescriptor
            {
                ClientId = ConsoleClientId,
                ClientType = ClientTypes.Public,
                ConsentType = ConsentTypes.Implicit,
                DisplayName = section["DisplayName"] ?? ConsoleClientId
            };
            descriptor.RedirectUris.UnionWith(redirects);
            descriptor.PostLogoutRedirectUris.UnionWith(postLogout);
            descriptor.Permissions.Add(Permissions.Endpoints.Token);
            descriptor.Permissions.Add(Permissions.Endpoints.Authorization);
            descriptor.Permissions.Add(Permissions.Endpoints.EndSession);
            descriptor.Permissions.Add(Permissions.GrantTypes.AuthorizationCode);
            descriptor.Permissions.Add(Permissions.ResponseTypes.Code);
            descriptor.Requirements.Add(Requirements.Features.ProofKeyForCodeExchange);

            await clients.CreateAsync(descriptor, cancellationToken);
            audit.Record(new AuditEvent("example.client-registered", ConsoleClientId));
            return;
        }

        if (!environment.IsDevelopment())
            return;

        var current = new OpenIddictApplicationDescriptor();
        await clients.PopulateAsync(current, existing, cancellationToken);
        if (current.RedirectUris.SetEquals(redirects) && current.PostLogoutRedirectUris.SetEquals(postLogout))
            return;

        current.RedirectUris.Clear();
        current.RedirectUris.UnionWith(redirects);
        current.PostLogoutRedirectUris.Clear();
        current.PostLogoutRedirectUris.UnionWith(postLogout);
        await clients.UpdateAsync(existing, current, cancellationToken);
        audit.Record(new AuditEvent("client.redirect-uris-changed", ConsoleClientId));
    }

    private async Task SetDevelopmentPasswordAsync(string password)
    {
        var admin = await users.FindByNameAsync("admin") ?? throw new InvalidOperationException("There is no account admin.");
        var locked = await users.IsLockedOutAsync(admin);
        var known = await users.CheckPasswordAsync(admin, password);
        if (known && !locked)
            return;

        if (locked)
            Ensure(await users.SetLockoutEndDateAsync(admin, null));
        if (!known)
            Ensure(await users.ResetPasswordAsync(admin, await users.GeneratePasswordResetTokenAsync(admin), password));
        audit.Record(new AuditEvent("password.reset", new Principal(PrincipalKind.User, admin.Id).ToKey()));
    }

    private static Uri[] ConfiguredUris(IConfigurationSection section, string name)
        => [.. (section.GetSection(name).Get<string[]>() ?? []).Select(uri => new Uri(uri))];

    private static void Ensure(IdentityResult result)
    {
        if (!result.Succeeded)
            throw new InvalidOperationException(string.Join(", ", result.Errors.Select(e => e.Code)));
    }
}
