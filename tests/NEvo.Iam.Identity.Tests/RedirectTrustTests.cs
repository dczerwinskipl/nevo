using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NEvo.Messaging.Cqrs.Commands;
using OpenIddict.Abstractions;
using static OpenIddict.Abstractions.OpenIddictConstants;
using static NEvo.Iam.Identity.Tests.ManagementIdentityHost;

namespace NEvo.Iam.Identity.Tests;

/// <summary>The host's trusted redirect URIs (architecture §7f, H4–H9).</summary>
public sealed class RedirectTrustTests
{
    private const string Listed = IdentityHost.RedirectUri;
    private const string SignedOut = "https://client.test/signed-out";

    /// <summary>Unlisted URIs that differ from a listed one only slightly.</summary>
    private static string[] Variants(string listed)
    {
        var uri = new Uri(listed);
        var origin = "https://client.test";
        return
        [
            $"{origin}:8443{uri.AbsolutePath}",
            $"{origin}:443{uri.AbsolutePath}",
            $"{origin}{uri.AbsolutePath}-other",
            $"https://CLIENT.test{uri.AbsolutePath}",
            $"{listed}/",
            $"{listed}?x=1",
            $"{origin}/another/path"
        ];
    }

    [Fact]
    public async Task H4_OutsideDevelopmentAnEmptyListTrustsNothing()
    {
        await using var management = await ManagementIdentityHost.StartAsync(environment: "Production", trusted: [], seed: false);
        var host = management.Host;
        await WriteToStoreAsync(host, IdentityHost.WebClient, [Listed]);
        await host.RegisterAsync(new Clients.ClientRegistration(IdentityHost.ServiceClient, "Worker")
        {
            Secret = IdentityHost.Secret,
            GrantTypes = ["client_credentials"],
            Scopes = ["api"]
        });
        await management.AccountAsync("alice");

        await RefusedAsNotTrusted(management, new RegisterClient("new", "New", null, ["authorization_code"], [Listed], null, null));
        await RefusedAsNotTrusted(management, new ChangeClientRedirectUris(IdentityHost.WebClient, ["https://client.test/next"]));

        (await ClientAsync(host, "new")).Should().BeNull();
        (await RedirectUrisAsync(host, IdentityHost.WebClient)).Should().Equal(Listed);

        var cookie = await host.CookieAsync("/test/sign-in?user=alice");
        var challenge = IdentityHost.Pkce().Challenge;
        string[] requests =
        [
            IdentityHost.AuthorizePath(challenge),
            IdentityHost.AuthorizePath(challenge, extra: "&prompt=none"),
            IdentityHost.AuthorizePath(challenge, scope: "unknown"),
            IdentityHost.AuthorizePath(challenge, pkce: false)
        ];
        foreach (var path in requests)
        {
            await LocalRefusal(host, path, cookie);
            await LocalRefusal(host, path, cookie: null);
        }

        (await host.ClientCredentialsAsync()).Status.Should().Be(HttpStatusCode.OK);
        management.Logs.Entries.Should()
            .Contain(e => e.Level == LogLevel.Warning && e.Message.Contains("TrustedRedirectUris is empty"))
            .And.Contain(e => e.Level == LogLevel.Warning && e.Message.Contains("Authorization refused: client web"));
    }

    [Fact]
    public async Task H5_AnUnlistedUriIsRefusedAtRegistrationAndChange()
    {
        await using var management = await ManagementIdentityHost.StartAsync(environment: "Production", trusted: [Listed, SignedOut]);
        var host = management.Host;

        foreach (var variant in Variants(Listed))
        {
            await RefusedAsNotTrusted(management, new RegisterClient("new", "New", null, ["authorization_code"], [variant], null, null));
            await RefusedAsNotTrusted(management, new RegisterClient("new", "New", null, ["authorization_code"], [Listed, variant], null, null));
            await RefusedAsNotTrusted(management, new ChangeClientRedirectUris(IdentityHost.WebClient, [variant]));
        }

        foreach (var variant in Variants(SignedOut))
            await RefusedAsNotTrusted(management, new RegisterClient("new", "New", null, ["authorization_code"], [Listed], [variant], null));

        (await ClientAsync(host, "new")).Should().BeNull();
        (await RedirectUrisAsync(host, IdentityHost.WebClient)).Should().Equal(Listed);
        await management.Ok(new RegisterClient("new", "New", null, ["authorization_code"], [Listed], [SignedOut], null));
    }

    [Fact]
    public async Task H5_EndSessionRefusesAnUnlistedUriWithoutARedirect()
    {
        await using var management = await ManagementIdentityHost.StartAsync(environment: "Production", trusted: [Listed, SignedOut]);
        var host = management.Host;
        await management.Ok(new RegisterClient("listed", "Listed", null, ["authorization_code"], [Listed], [SignedOut], null));
        var variants = Variants(SignedOut);
        for (var i = 0; i < variants.Length; i++)
            await WriteToStoreAsync(host, $"variant{i}", [Listed], [variants[i]]);

        for (var i = 0; i < variants.Length; i++)
        {
            var path = "/connect/logout?post_logout_redirect_uri=" + Uri.EscapeDataString(variants[i]);
            await LocalRefusal(host, path, cookie: null);
            await LocalRefusal(host, path + $"&client_id=variant{i}", cookie: null);

            using var post = await host.Client.PostAsync("/connect/logout",
                IdentityHost.Form(("post_logout_redirect_uri", variants[i]), ("client_id", $"variant{i}")));
            post.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            post.Headers.Location.Should().BeNull();
        }

        var trusted = "/connect/logout?post_logout_redirect_uri=" + Uri.EscapeDataString(SignedOut);
        (await host.GetAsync(trusted)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await host.GetAsync(trusted + "&client_id=listed")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task H6_AClientWhoseUriTheHostRemovedGetsNothing(bool keepsTheRequestedUri)
    {
        const string Second = "https://client.test/next";
        string database, cookie, code, verifier;
        TokenResponse tokens;
        await using (var before = await IdentityHost.StartAsync(environment: "Production"))
        {
            // The client also registers a second URI: removing only that one is enough.
            await using (var scope = before.Scope())
            {
                IdentityHost.Ok(await scope.ServiceProvider.GetRequiredService<Clients.IamClientRegistrations>()
                    .UpdateRedirectUrisAsync(IdentityHost.WebClient, [new Uri(Listed), new Uri(Second)], default));
            }

            await before.CreateUserAsync("alice");
            tokens = await before.AuthorizationCodeAsync("alice");
            cookie = await before.CookieAsync("/test/sign-in?user=alice");
            (verifier, var challenge) = IdentityHost.Pkce();
            code = IdentityHost.Query((await before.GetAsync(IdentityHost.AuthorizePath(challenge), cookie)).Headers.Location!, "code");
            code.Should().NotBeEmpty();
            database = before.DatabaseFile!;
            before.KeepDatabase = true;
        }

        await using (var after = await IdentityHost.StartAsync(environment: "Production", database: database, seed: false,
                         trusted: keepsTheRequestedUri ? [Listed] : [Second]))
        {
            after.KeepDatabase = true;
            await LocalRefusal(after, IdentityHost.AuthorizePath(IdentityHost.Pkce().Challenge), cookie);
            await LocalRefusal(after, IdentityHost.AuthorizePath(IdentityHost.Pkce().Challenge, extra: "&prompt=none"), cookie);
            var exchanged = await after.ExchangeAsync(code, verifier);
            exchanged.Error.Should().Be("invalid_grant");
            var refreshed = await after.RefreshAsync(tokens.RefreshToken);
            refreshed.Error.Should().Be("invalid_grant");
        }

        // With the URIs listed again the same code and refresh token work, so the list alone refused them.
        await using var restored = await IdentityHost.StartAsync(environment: "Production", database: database, seed: false);
        (await restored.ExchangeAsync(code, verifier)).Status.Should().Be(HttpStatusCode.OK);
        (await restored.RefreshAsync(tokens.RefreshToken)).Status.Should().Be(HttpStatusCode.OK);
    }

    [Theory]
    [InlineData("http://client.test/callback")]
    [InlineData("http://localhost:5000/callback")]
    [InlineData("http://127.0.0.1/callback")]
    [InlineData("http://127.1:5000/callback")]
    [InlineData("https://client.test/callback#part")]
    [InlineData("https://user@client.test/callback")]
    [InlineData("https://@client.test/callback")]
    [InlineData("https://*.client.test/callback")]
    [InlineData("https://client.test/*")]
    [InlineData("/callback")]
    [InlineData("myapp:/callback")]
    public async Task H7_AnInvalidEntryFailsStartupAndIsNamed(string entry)
    {
        await using var host = await IdentityHost.StartAsync(environment: "Production", start: false, trusted: [Listed, entry]);

        var start = () => host.App.StartAsync();

        (await start.Should().ThrowAsync<OptionsValidationException>()).Which.Message.Should().Contain($"'{entry}' is invalid");
    }

    [Theory]
    [InlineData("http://127.0.0.1:5000/callback")]
    [InlineData("http://[::1]:5000/callback")]
    [InlineData("com.example.app:/callback")]
    public async Task H7_TheNativeExceptionsAreForPublicClientsOnly(string uri)
    {
        await using var management = await ManagementIdentityHost.StartAsync(environment: "Production", trusted: [uri], seed: false);
        var host = management.Host;
        var secret = new string('s', 32);

        await management.Ok(new RegisterClient("native", "Native", null, ["authorization_code"], [uri], [uri], null));
        await RefusedAsNotTrusted(management, new RegisterClient("web", "Web", secret, ["authorization_code"], [uri], null, null));

        await WriteToStoreAsync(host, "confidential", [uri], [uri], secret);
        await RefusedAsNotTrusted(management, new ChangeClientRedirectUris("confidential", [uri]));
        var challenge = IdentityHost.Pkce().Challenge;
        string Authorize(string client) => $"/connect/authorize?response_type=code&client_id={client}"
            + $"&redirect_uri={Uri.EscapeDataString(uri)}&code_challenge={challenge}&code_challenge_method=S256&prompt=none";
        await LocalRefusal(host, Authorize("confidential"), cookie: null);
        await LocalRefusal(host, $"/connect/logout?client_id=confidential&post_logout_redirect_uri={Uri.EscapeDataString(uri)}", cookie: null);
        // The public client gets past the policy: the answer goes to its URI.
        (await host.GetAsync(Authorize("native"))).Headers.Location!.OriginalString.Should().StartWith(uri);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InDevelopmentAnEmptyListTrustsEveryUriAndAGivenOneApplies(bool listed)
    {
        await using var management = await ManagementIdentityHost.StartAsync(
            environment: "Development", trusted: listed ? [Listed] : [], seed: false);
        var command = new RegisterClient("new", "New", null, ["authorization_code"], ["http://dev.test/callback"], null, null);

        if (listed)
        {
            await RefusedAsNotTrusted(management, command);
        }
        else
        {
            await management.Ok(command);
            management.Logs.Entries.Should().Contain(e => e.Level == LogLevel.Warning && e.Message.Contains("in Development every"));
        }
    }

    [Fact]
    public async Task H8_NoPermissionChangesThePolicyOrReachesAnUnlistedUri()
    {
        const string Unlisted = "https://attacker.test/callback";
        await using var management = await ManagementIdentityHost.StartAsync(environment: "Production", trusted: [Listed]);
        var host = management.Host;
        var manager = await management.ServiceTokenAsync("manager", "iam.clients.manage", "iam.accounts.manage", "iam.accounts.read");

        await RefusedAsNotTrusted(management, new RegisterClient("new", "New", null, ["authorization_code"], [Unlisted], null, null));
        await RefusedAsNotTrusted(management, new ChangeClientRedirectUris(IdentityHost.WebClient, [Unlisted]));
        var register = await management.SendAsync(HttpMethod.Post, "/iam/clients", manager,
            new { clientId = "new", displayName = "New", confidential = false, grantTypes = new[] { "authorization_code" }, redirectUris = new[] { Unlisted } });
        register.IsSuccessStatusCode.Should().BeFalse();
        var change = await management.SendAsync(HttpMethod.Post, "/iam/clients/redirect-uris", manager,
            new { clientId = IdentityHost.WebClient, redirectUris = new[] { Unlisted } });
        change.IsSuccessStatusCode.Should().BeFalse();

        (await ClientAsync(host, "new")).Should().BeNull();
        (await RedirectUrisAsync(host, IdentityHost.WebClient)).Should().Equal(Listed);
        await LocalRefusal(host, IdentityHost.AuthorizePath(IdentityHost.Pkce().Challenge)
            .Replace(Uri.EscapeDataString(Listed), Uri.EscapeDataString(Unlisted)), cookie: null);
        host.Services.GetRequiredService<IOptions<IamIdentityOptions>>().Value.TrustedRedirectUris.Should().Equal(Listed);
    }

    [Fact]
    public async Task H9_AListedUriWorksOnlyWithPkceAndOnlyForTheClientThatRegisteredIt()
    {
        const string OtherListed = "https://client.test/next";
        await using var host = await IdentityHost.StartAsync(environment: "Production", trusted: [Listed, OtherListed]);
        await host.CreateUserAsync("alice");

        var tokens = await host.AuthorizationCodeAsync("alice");
        (await host.RefreshAsync(tokens.RefreshToken)).Status.Should().Be(HttpStatusCode.OK);

        var cookie = await host.CookieAsync("/test/sign-in?user=alice");
        var challenge = IdentityHost.Pkce().Challenge;
        var withoutPkce = await host.GetAsync(IdentityHost.AuthorizePath(challenge, pkce: false), cookie);
        (withoutPkce.Headers.Location is { } location ? IdentityHost.Query(location, "code") : "").Should().BeEmpty();
        withoutPkce.IsSuccessStatusCode.Should().BeFalse();
        await LocalRefusal(host, IdentityHost.AuthorizePath(challenge)
            .Replace(Uri.EscapeDataString(Listed), Uri.EscapeDataString(OtherListed)), cookie);
    }

    private static async Task RefusedAsNotTrusted(ManagementIdentityHost management, Command command)
    {
        var before = management.Failures().Count(a => a.ReasonCode == "redirect-not-trusted");

        IdentityHost.Error(await management.As(Root, command)).Should()
            .BeAssignableTo<System.ComponentModel.DataAnnotations.ValidationException>(command.ToString());

        management.Failures().Count(a => a.ReasonCode == "redirect-not-trusted").Should().Be(before + 1, command.ToString());
    }

    private static async Task LocalRefusal(IdentityHost host, string path, string? cookie)
    {
        using var response = await host.GetAsync(path, cookie);
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest, path);
        response.Headers.Location.Should().BeNull(path);
    }

    /// <summary>A client with the authorization code flow, written past NEvo's client operations and so past the policy.</summary>
    private static async Task WriteToStoreAsync(
        IdentityHost host, string clientId, string[] redirectUris, string[]? postLogoutUris = null, string? secret = null)
    {
        var descriptor = new OpenIddictApplicationDescriptor
        {
            ClientId = clientId,
            ClientSecret = secret,
            ClientType = secret is null ? ClientTypes.Public : ClientTypes.Confidential,
            ConsentType = ConsentTypes.Implicit
        };
        descriptor.RedirectUris.UnionWith(redirectUris.Select(u => new Uri(u)));
        descriptor.PostLogoutRedirectUris.UnionWith((postLogoutUris ?? []).Select(u => new Uri(u)));
        descriptor.Permissions.UnionWith(
        [
            Permissions.Endpoints.Authorization, Permissions.Endpoints.Token, Permissions.Endpoints.EndSession,
            Permissions.GrantTypes.AuthorizationCode, Permissions.GrantTypes.RefreshToken, Permissions.ResponseTypes.Code, Permissions.Prefixes.Scope + "api",
            // With the refresh token grant: the requests ask for offline_access, which OpenIddict would otherwise refuse itself.
            Permissions.Prefixes.Scope + Scopes.OfflineAccess
        ]);
        descriptor.Requirements.Add(Requirements.Features.ProofKeyForCodeExchange);
        IdentityHost.Ok(await host.Operation(async services =>
            await services.GetRequiredService<IOpenIddictApplicationManager>().CreateAsync(descriptor)));
    }

    private static async Task<object?> ClientAsync(IdentityHost host, string clientId)
    {
        await using var scope = host.Scope();
        return await scope.ServiceProvider.GetRequiredService<IOpenIddictApplicationManager>().FindByClientIdAsync(clientId);
    }

    private static async Task<IReadOnlyList<string>> RedirectUrisAsync(IdentityHost host, string clientId)
    {
        await using var scope = host.Scope();
        var applications = scope.ServiceProvider.GetRequiredService<IOpenIddictApplicationManager>();
        return await applications.GetRedirectUrisAsync((await applications.FindByClientIdAsync(clientId))!);
    }
}
