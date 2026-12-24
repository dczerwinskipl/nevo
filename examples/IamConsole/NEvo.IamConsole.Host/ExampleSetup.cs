using LanguageExt;
using Microsoft.AspNetCore.Identity;
using NEvo.Audit;
using NEvo.Authorization;
using NEvo.Iam;
using NEvo.Iam.Identity;
using NEvo.Transactions;
using OpenIddict.Abstractions;

namespace NEvo.IamConsole.Host;

/// <summary>
/// At every start: <c>admin</c> gets the password of <c>Example:AdminPassword</c> (the password policy applies to it too) and is
/// unlocked, and the console's client gets the configured addresses, which may have changed since the database was created.
/// </summary>
internal sealed class ExampleSetup(IServiceProvider services, IConfiguration configuration) : IHostedService
{
    private const string Console = "iam-admin";

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await using var scope = services.CreateAsyncScope();
        using var identity = scope.ServiceProvider.GetRequiredService<IExecutionIdentityScope>().Begin(ExecutionIdentity.System("example-setup"));
        var result = await scope.ServiceProvider.GetRequiredService<IAuditedExecutor>().ExecuteAsync<IServiceProvider, Unit>(
            "example.console-setup", new TransactionPolicy(StoreKey: IamPersistence.StoreKey), async (provider, token) =>
            {
                if (configuration["Example:AdminPassword"] is { Length: > 0 } password)
                    await SetPasswordAsync(provider, password);
                await SetAddressesAsync(provider, token);
                return Unit.Default;
            }, cancellationToken);
        result.IfLeft(error => throw new InvalidOperationException("The setup of the example failed.", error));
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    private static async Task SetPasswordAsync(IServiceProvider provider, string password)
    {
        var users = provider.GetRequiredService<UserManager<IamUser>>();
        var admin = await users.FindByNameAsync("admin") ?? throw new InvalidOperationException("There is no account admin.");
        var locked = await users.IsLockedOutAsync(admin);
        var known = await users.CheckPasswordAsync(admin, password);
        if (known && !locked)
            return;

        if (locked)
            Ensure(await users.SetLockoutEndDateAsync(admin, null));
        if (!known)
            Ensure(await users.ResetPasswordAsync(admin, await users.GeneratePasswordResetTokenAsync(admin), password));
        provider.GetRequiredService<IAuditLog>().Record(new AuditEvent("password.reset", new Principal(PrincipalKind.User, admin.Id).ToKey()));
    }

    private async Task SetAddressesAsync(IServiceProvider provider, CancellationToken cancellationToken)
    {
        var clients = provider.GetRequiredService<IOpenIddictApplicationManager>();
        if (await clients.FindByClientIdAsync(Console, cancellationToken) is not { } client)
            return;

        Uri[] Configured(string name) => [.. (configuration.GetSection($"Example:Setup:Clients:{Console}:{name}").Get<string[]>() ?? []).Select(uri => new Uri(uri))];
        var (redirects, signedOut) = (Configured("RedirectUris"), Configured("PostLogoutRedirectUris"));
        var descriptor = new OpenIddictApplicationDescriptor();
        await clients.PopulateAsync(descriptor, client, cancellationToken);
        if (descriptor.RedirectUris.SetEquals(redirects) && descriptor.PostLogoutRedirectUris.SetEquals(signedOut))
            return;

        descriptor.RedirectUris.Clear();
        descriptor.RedirectUris.UnionWith(redirects);
        descriptor.PostLogoutRedirectUris.Clear();
        descriptor.PostLogoutRedirectUris.UnionWith(signedOut);
        await clients.UpdateAsync(client, descriptor, cancellationToken);
        provider.GetRequiredService<IAuditLog>().Record(new AuditEvent("client.redirect-uris-changed", Console));
    }

    private static void Ensure(IdentityResult result)
    {
        if (!result.Succeeded)
            throw new InvalidOperationException(string.Join(", ", result.Errors.Select(e => e.Code)));
    }
}
