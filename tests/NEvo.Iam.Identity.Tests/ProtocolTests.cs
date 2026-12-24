using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using OpenIddict.Server;
using NEvo.Iam.Identity.Clients;
using OpenIddict.Abstractions;

namespace NEvo.Iam.Identity.Tests;

/// <summary>AC10: flows, token contents, identity resolution, key requirements and abuse protection.</summary>
public sealed class ProtocolTests
{
    // Protocol metadata that OpenIddict puts in every access token; anything else must be in the documented claim list.
    private static readonly string[] Metadata = ["jti", "iat", "oi_prst", "oi_au_id", "oi_tkn_id"];

    private static void ShouldCarry(JsonElement claims, params string[] documented)
        => claims.EnumerateObject().Select(p => p.Name).Except(Metadata).Should().BeEquivalentTo(documented);

    [Fact]
    public async Task AuthorizationCodeWithPkceIssuesAUserTokenWithExactlyTheDocumentedClaims()
    {
        await using var host = await IdentityHost.StartAsync();
        var alice = await host.CreateUserAsync("alice");

        var tokens = await host.AuthorizationCodeAsync("alice");

        var claims = IdentityHost.Claims(tokens.AccessToken);
        ShouldCarry(claims, "sub", "principal_kind", "name", "client_id", "scope", "aud", "iss", "exp");
        claims.GetProperty("sub").GetString().Should().Be(alice.Id);
        claims.GetProperty("principal_kind").GetString().Should().Be("user");
        claims.GetProperty("name").GetString().Should().Be("alice");
        claims.GetProperty("client_id").GetString().Should().Be(IdentityHost.WebClient);
        claims.GetProperty("scope").GetString().Should().Be("api offline_access");
        claims.GetProperty("aud").GetString().Should().Be("orders-api");
        claims.GetProperty("iss").GetString().Should().Be("https://localhost/");

        // Issued, redeemed and rotated without an audited operation.
        var issued = host.Audits().Count;
        var refreshed = await host.RefreshAsync(tokens.RefreshToken);
        refreshed.Status.Should().Be(HttpStatusCode.OK, refreshed.Body.ToString());
        ShouldCarry(IdentityHost.Claims(refreshed.AccessToken), "sub", "principal_kind", "name", "client_id", "scope", "aud", "iss", "exp");
        host.Audits().Count.Should().Be(issued);
        host.Tokens().Should().Contain(t => t.Status == OpenIddictConstants.Statuses.Redeemed);
        host.Authorizations().Should().ContainSingle();
    }

    [Fact]
    public async Task ClientCredentialsIssuesAServiceTokenWithoutName()
    {
        await using var host = await IdentityHost.StartAsync();

        var tokens = await host.ClientCredentialsAsync();

        tokens.Status.Should().Be(HttpStatusCode.OK, tokens.Body.ToString());
        var claims = IdentityHost.Claims(tokens.AccessToken);
        ShouldCarry(claims, "sub", "principal_kind", "client_id", "scope", "aud", "iss", "exp");
        claims.GetProperty("sub").GetString().Should().Be(IdentityHost.ServiceClient);
        claims.GetProperty("principal_kind").GetString().Should().Be("service");
        claims.GetProperty("client_id").GetString().Should().Be(IdentityHost.ServiceClient);
        tokens.Body.TryGetProperty("refresh_token", out _).Should().BeFalse();
    }

    [Fact]
    public async Task TokensResolveToTheirPrincipalThroughHttpIdentity()
    {
        await using var host = await IdentityHost.StartAsync();
        var alice = await host.CreateUserAsync("alice");

        (await WhoAmI((await host.ClientCredentialsAsync()).AccessToken)).Should().Be($"Service:{IdentityHost.ServiceClient}");
        (await WhoAmI((await host.AuthorizationCodeAsync("alice")).AccessToken)).Should().Be($"User:{alice.Id}");

        async Task<string> WhoAmI(string accessToken)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "/test/whoami");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            var response = await host.Client.SendAsync(request);
            response.StatusCode.Should().Be(HttpStatusCode.OK);
            return await response.Content.ReadAsStringAsync();
        }
    }

    [Fact]
    public async Task AnAuthorizationRequestWithoutPkceIsRejected()
    {
        await using var host = await IdentityHost.StartAsync();
        await host.CreateUserAsync("alice");
        var cookie = await host.CookieAsync("/test/sign-in?user=alice");

        var response = await host.GetAsync(IdentityHost.AuthorizePath(IdentityHost.Pkce().Challenge, pkce: false), cookie);

        var location = response.Headers.Location;
        var error = location is null ? await response.Content.ReadAsStringAsync() : IdentityHost.Query(location, "error");
        error.Should().Contain("invalid_request");
        (location is null ? "" : IdentityHost.Query(location, "code")).Should().BeEmpty();
        host.Tokens().Should().BeEmpty();
    }

    [Fact]
    public async Task ThePlainCodeChallengeMethodIsRejected()
    {
        await using var host = await IdentityHost.StartAsync();
        await host.CreateUserAsync("alice");
        var cookie = await host.CookieAsync("/test/sign-in?user=alice");
        var challenge = IdentityHost.Pkce().Challenge;

        var response = await host.GetAsync(
            IdentityHost.AuthorizePath(challenge).Replace("code_challenge_method=S256", "code_challenge_method=plain"), cookie);

        var location = response.Headers.Location;
        var error = location is null ? await response.Content.ReadAsStringAsync() : IdentityHost.Query(location, "error");
        error.Should().Contain("invalid_request");
        host.Tokens().Should().BeEmpty();
    }

    [Theory]
    [InlineData("password")]
    [InlineData("implicit")]
    public async Task PasswordAndImplicitGrantsAreRejected(string grant)
    {
        await using var host = await IdentityHost.StartAsync();
        await host.CreateUserAsync("alice");

        var tokens = await host.TokenAsync(("grant_type", grant), ("client_id", IdentityHost.WebClient),
            ("username", "alice"), ("password", IdentityHost.Password));

        tokens.Status.Should().Be(HttpStatusCode.BadRequest);
        tokens.Error.Should().Be("unsupported_grant_type");

        var cookie = await host.CookieAsync("/test/sign-in?user=alice");
        var authorize = await host.GetAsync(
            IdentityHost.AuthorizePath(IdentityHost.Pkce().Challenge).Replace("response_type=code", "response_type=token"), cookie);
        (authorize.Headers.Location?.ToString() ?? "").Should().NotContain("access_token");
    }

    [Fact]
    public async Task TheAuthorizeEndpointAcceptsOnlyTheApplicationScheme()
    {
        await using var host = await IdentityHost.StartAsync();
        await host.CreateUserAsync("alice");
        var twoFactor = await host.CookieAsync("/test/two-factor?user=alice");
        twoFactor.Should().Contain("Identity.TwoFactorUserId");

        var response = await host.GetAsync(IdentityHost.AuthorizePath(IdentityHost.Pkce().Challenge), twoFactor);

        response.StatusCode.Should().Be(HttpStatusCode.Found);
        response.Headers.Location!.ToString().Should().Contain("/Account/Login");
    }

    [Fact]
    public async Task CookiesAreSecureByDefault()
    {
        await using var host = await IdentityHost.StartAsync();
        await host.CreateUserAsync("alice");

        var response = await host.Client.PostAsync("/test/sign-in?user=alice", null);

        var cookie = response.Headers.GetValues("Set-Cookie").Single().ToLowerInvariant();
        cookie.Should().Contain("secure").And.Contain("httponly").And.Contain("samesite=lax");
    }

    [Fact]
    public async Task LogoutNeedsAConfirmationWithAnAntiforgeryToken()
    {
        await using var host = await IdentityHost.StartAsync();
        await host.CreateUserAsync("alice");
        var cookie = await host.CookieAsync("/test/sign-in?user=alice");

        var asked = await host.GetAsync("/connect/logout?state=s1", cookie);
        using var post = new HttpRequestMessage(HttpMethod.Post, "/connect/logout") { Content = IdentityHost.Form(("state", "s1")) };
        post.Headers.Add("Cookie", cookie);
        var forged = await host.Client.SendAsync(post);

        foreach (var response in new[] { asked, forged })
        {
            response.StatusCode.Should().Be(HttpStatusCode.OK);
            var page = LoginPage.Read(await response.Content.ReadAsStringAsync());
            page.Kind.Should().Be("logout");
            page.Model.GetProperty("hidden").GetProperty("state").GetString().Should().Be("s1");
            EndsTheSession(response).Should().BeFalse();
        }
    }

    [Fact]
    public async Task AConfirmedLogoutEndsTheSession()
    {
        await using var host = await IdentityHost.StartAsync();
        await host.CreateUserAsync("alice");
        var browser = new FormClient(host.Client);
        await browser.PostAsync("/test/sign-in?user=alice");
        var (_, page) = await browser.GetAsync("/connect/logout");

        var (response, _) = await browser.SubmitAsync(page);

        response.StatusCode.Should().Be(HttpStatusCode.Found);
        EndsTheSession(response).Should().BeTrue();
    }

    [Fact]
    public async Task LogoutWithoutASessionAsksNothing()
    {
        await using var host = await IdentityHost.StartAsync();

        (await host.GetAsync("/connect/logout")).StatusCode.Should().Be(HttpStatusCode.Found);
    }

    [Theory]
    [InlineData("alice", true)]
    [InlineData("bob", false)]
    public async Task AnIdTokenHintConfirmsTheLogoutOfItsOwnUserOnly(string signedIn, bool ends)
    {
        await using var host = await IdentityHost.StartAsync();
        await host.CreateUserAsync("alice");
        await host.CreateUserAsync("bob");
        var hint = await IdTokenAsync(host, "alice");

        var response = await host.GetAsync(
            $"/connect/logout?id_token_hint={Uri.EscapeDataString(hint)}", await host.CookieAsync($"/test/sign-in?user={signedIn}"));

        response.StatusCode.Should().Be(ends ? HttpStatusCode.Found : HttpStatusCode.OK);
        EndsTheSession(response).Should().Be(ends);
    }

    private static async Task<string> IdTokenAsync(IdentityHost host, string user)
    {
        var (verifier, challenge) = IdentityHost.Pkce();
        var response = await host.GetAsync(
            IdentityHost.AuthorizePath(challenge, "openid"), await host.CookieAsync($"/test/sign-in?user={user}"));
        var tokens = await host.ExchangeAsync(IdentityHost.Query(response.Headers.Location!, "code"), verifier);
        return tokens.Body.GetProperty("id_token").GetString()!;
    }

    private static bool EndsTheSession(HttpResponseMessage response)
        => response.Headers.TryGetValues("Set-Cookie", out var cookies)
           && cookies.Any(c => c.StartsWith(".AspNetCore.Identity.Application=;", StringComparison.Ordinal));

    [Fact]
    public async Task PromptNoneWithoutASessionReturnsLoginRequired()
    {
        await using var host = await IdentityHost.StartAsync();

        var response = await host.GetAsync(IdentityHost.AuthorizePath(IdentityHost.Pkce().Challenge, extra: "&prompt=none"));

        IdentityHost.Query(response.Headers.Location!, "error").Should().Be("login_required");
    }

    [Fact]
    public async Task ADeactivatedAccountCannotRefreshAndCannotAuthorize()
    {
        await using var host = await IdentityHost.StartAsync();
        var alice = await host.CreateUserAsync("alice");
        var tokens = await host.AuthorizationCodeAsync("alice");
        var cookie = await host.CookieAsync("/test/sign-in?user=alice");

        await host.ChangeUserAsync(alice.Id, (users, user) =>
        {
            user.IsDeactivated = true;
            return users.UpdateAsync(user);
        });

        var refreshed = await host.RefreshAsync(tokens.RefreshToken);
        refreshed.Error.Should().Be("invalid_grant");
        var authorize = await host.GetAsync(IdentityHost.AuthorizePath(IdentityHost.Pkce().Challenge), cookie);
        authorize.Headers.Location!.ToString().Should().Contain("/Account/Login");
    }

    [Fact]
    public async Task AChangedSecurityStampFailsTheCodeExchangeAndRefresh()
    {
        await using var host = await IdentityHost.StartAsync();
        var alice = await host.CreateUserAsync("alice");
        var tokens = await host.AuthorizationCodeAsync("alice");
        var (verifier, challenge) = IdentityHost.Pkce();
        var cookie = await host.CookieAsync("/test/sign-in?user=alice");
        var authorize = await host.GetAsync(IdentityHost.AuthorizePath(challenge), cookie);
        var code = IdentityHost.Query(authorize.Headers.Location!, "code");

        await host.ChangeUserAsync(alice.Id, (users, user) => users.UpdateSecurityStampAsync(user));

        (await host.ExchangeAsync(code, verifier)).Error.Should().Be("invalid_grant");
        (await host.RefreshAsync(tokens.RefreshToken)).Error.Should().Be("invalid_grant");
    }

    [Fact]
    public async Task ReusingARotatedRefreshTokenRevokesItsChain()
    {
        await using var host = await IdentityHost.StartAsync(settings: ("Iam:Identity:TokenRequestLimit", "100"));
        await host.CreateUserAsync("alice");
        var tokens = await host.AuthorizationCodeAsync("alice");
        var rotated = await host.RefreshAsync(tokens.RefreshToken);
        rotated.Status.Should().Be(HttpStatusCode.OK, rotated.Body.ToString());

        // Past OpenIddict's reuse leeway the redeemed token is a replay.
        await host.Operation(async services =>
        {
            var db = services.GetRequiredService<IamDbContext>();
            foreach (var token in db.Set<OpenIddict.EntityFrameworkCore.Models.OpenIddictEntityFrameworkCoreToken>().ToList()
                         .Where(t => t.Status == OpenIddictConstants.Statuses.Redeemed))
                token.RedemptionDate = DateTime.UtcNow.AddMinutes(-10);
            await db.SaveChangesAsync();
        });
        (await host.RefreshAsync(tokens.RefreshToken)).Error.Should().Be("invalid_grant");

        (await host.RefreshAsync(rotated.RefreshToken)).Error.Should().Be("invalid_grant");
        host.Tokens().Should().NotContain(t => t.Status == OpenIddictConstants.Statuses.Valid);
    }

    [Fact]
    public async Task TheRevocationEndpointRevokesARefreshToken()
    {
        await using var host = await IdentityHost.StartAsync();
        await host.CreateUserAsync("alice");
        var tokens = await host.AuthorizationCodeAsync("alice");

        var response = await host.Client.PostAsync("/connect/revoke",
            IdentityHost.Form(("client_id", IdentityHost.WebClient), ("token", tokens.RefreshToken)));

        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        (await host.RefreshAsync(tokens.RefreshToken)).Error.Should().Be("invalid_grant");
        host.Tokens().Should().Contain(t => t.Status == OpenIddictConstants.Statuses.Revoked);
    }

    [Fact]
    public async Task TheTokenEndpointRejectsBursts()
    {
        await using var host = await IdentityHost.StartAsync(settings: ("Iam:Identity:TokenRequestLimit", "3"));

        var statuses = new List<HttpStatusCode>();
        for (var i = 0; i < 5; i++)
            statuses.Add((await host.TokenAsync(("grant_type", "client_credentials"), ("client_id", IdentityHost.ServiceClient), ("client_secret", "wrong"))).Status);

        statuses.Take(3).Should().NotContain(HttpStatusCode.TooManyRequests);
        statuses.Skip(3).Should().AllBeEquivalentTo(HttpStatusCode.TooManyRequests);
    }

    [Fact]
    public async Task BehindAProxyTheRateLimitCountsTheForwardedClientAddress()
    {
        await using var host = await IdentityHost.StartAsync(
            pipeline: app =>
            {
                var forwarded = new ForwardedHeadersOptions { ForwardedHeaders = ForwardedHeaders.XForwardedFor };
                forwarded.KnownProxies.Clear();
                forwarded.KnownIPNetworks.Clear();
                app.UseForwardedHeaders(forwarded);
            },
            settings: ("Iam:Identity:TokenRequestLimit", "3"));

        async Task<HttpStatusCode> From(string address)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/connect/token")
            {
                Content = IdentityHost.Form(("grant_type", "client_credentials"), ("client_id", IdentityHost.ServiceClient), ("client_secret", "wrong"))
            };
            request.Headers.Add("X-Forwarded-For", address);
            return (await host.Client.SendAsync(request)).StatusCode;
        }

        for (var client = 1; client <= 5; client++)
            (await From($"203.0.113.{client}")).Should().NotBe(HttpStatusCode.TooManyRequests, "each client has its own limit");

        await From("198.51.100.1");
        await From("198.51.100.1");
        await From("198.51.100.1");
        (await From("198.51.100.1")).Should().Be(HttpStatusCode.TooManyRequests);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AfterACertificateRotationEarlierTokensStillWorkAndNewOnesUseTheNewKeys(bool fromFiles)
    {
        // The replacements expire before the retiring ones, so OpenIddict's own order would keep issuing with the old keys.
        using var signing = IdentityHost.Certificate("signing-next", X509KeyUsageFlags.DigitalSignature);
        using var encryption = IdentityHost.Certificate("encryption-next", X509KeyUsageFlags.KeyEncipherment);
        using var oldSigning = IdentityHost.Certificate("signing-old", X509KeyUsageFlags.DigitalSignature, years: 3);
        using var oldEncryption = IdentityHost.Certificate("encryption-old", X509KeyUsageFlags.KeyEncipherment, years: 3);

        TokenResponse before;
        string database;
        await using (var old = await IdentityHost.StartAsync(environment: "Production",
                         identity: i => i.UseSigningCertificate(oldSigning).UseEncryptionCertificate(oldEncryption)))
        {
            await old.CreateUserAsync("alice");
            before = await old.AuthorizationCodeAsync("alice");
            database = old.DatabaseFile!;
            old.KeepDatabase = true;
        }

        var files = new List<string>();
        (string, string)[] settings = [];
        if (fromFiles)
        {
            settings =
            [
                ("Iam:Identity:RetiringSigningCertificates:0:Path", Export(oldSigning, files)),
                ("Iam:Identity:RetiringSigningCertificates:0:Password", "p"),
                ("Iam:Identity:RetiringEncryptionCertificates:0:Path", Export(oldEncryption, files)),
                ("Iam:Identity:RetiringEncryptionCertificates:0:Password", "p")
            ];
        }

        try
        {
            await using var host = await IdentityHost.StartAsync(environment: "Production", database: database, seed: false,
                settings: settings,
                identity: i =>
                {
                    i.UseSigningCertificate(signing).UseEncryptionCertificate(encryption);
                    if (!fromFiles)
                        i.AddRetiringSigningCertificate(oldSigning).AddRetiringEncryptionCertificate(oldEncryption);
                });

            var refreshed = await host.RefreshAsync(before.RefreshToken);

            refreshed.Status.Should().Be(HttpStatusCode.OK, refreshed.Body.ToString());
            var server = host.Services.GetRequiredService<IOptionsMonitor<OpenIddictServerOptions>>().CurrentValue;
            Thumbprint(server.SigningCredentials[0].Key).Should().Be(signing.Thumbprint);
            Thumbprint(server.EncryptionCredentials[0].Key).Should().Be(encryption.Thumbprint);
            Header(refreshed.AccessToken, "kid").Should().Be(server.SigningCredentials[0].Key.KeyId)
                .And.NotBe(Header(before.AccessToken, "kid"));

            var published = JsonDocument.Parse(await host.Client.GetStringAsync("/.well-known/jwks")).RootElement
                .GetProperty("keys").EnumerateArray().Select(k => k.GetProperty("kid").GetString()).ToList();
            published.Should().Contain(Header(before.AccessToken, "kid")).And.Contain(Header(refreshed.AccessToken, "kid"));

            // The old access token stays valid until it expires.
            using var request = new HttpRequestMessage(HttpMethod.Get, "/test/whoami");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", before.AccessToken);
            (await host.Client.SendAsync(request)).StatusCode.Should().Be(HttpStatusCode.OK);
        }
        finally
        {
            files.ForEach(File.Delete);
        }

        static string Export(X509Certificate2 certificate, List<string> files)
        {
            var path = Path.Combine(Path.GetTempPath(), $"nevo-identity-{Guid.NewGuid():N}.pfx");
            File.WriteAllBytes(path, certificate.Export(X509ContentType.Pkcs12, "p"));
            files.Add(path);
            return path;
        }

        static string Thumbprint(SecurityKey key) => ((X509SecurityKey)key).Certificate.Thumbprint;

        static string? Header(string jwt, string name) => IdentityHost.Claims("." + jwt.Split('.')[0]).GetProperty(name).GetString();
    }

    [Theory]
    [InlineData("TokenRequestLimit", "0")]
    [InlineData("TokenRequestWindow", "00:00:00")]
    [InlineData("PruningInterval", "00:00:00")]
    [InlineData("PruningInterval", "50.00:00:00")]
    public async Task AnUnusableSettingFailsStartup(string setting, string value)
    {
        await using var host = await IdentityHost.StartAsync(start: false, settings: ($"Iam:Identity:{setting}", value));

        var start = () => host.App.StartAsync();

        (await start.Should().ThrowAsync<OptionsValidationException>()).Which.Message.Should().Contain(setting);
    }

    [Fact]
    public async Task TheLogoutFormCookieIsSecure()
    {
        await using var host = await IdentityHost.StartAsync();
        await host.CreateUserAsync("alice");

        var form = await host.GetAsync("/connect/logout", await host.CookieAsync("/test/sign-in?user=alice"));

        form.Headers.GetValues("Set-Cookie").Should().ContainSingle().Which.Should().ContainEquivalentOf("; secure");
    }

    [Fact]
    public async Task OutsideDevelopmentStartupFailsWithoutCertificates()
    {
        await using var host = await IdentityHost.StartAsync(environment: "Production", certificates: false, start: false);

        var start = () => host.App.StartAsync();

        (await start.Should().ThrowAsync<OptionsValidationException>()).Which.Message.Should().Contain("certificate outside Development");
    }

    [Fact]
    public async Task OutsideDevelopmentOtherKeysThanTheConfiguredOnesFailStartup()
    {
        await using var host = await IdentityHost.StartAsync(environment: "Production", start: false,
            services: services => services.AddOpenIddict().AddServer(server => server.AddEphemeralSigningKey()));

        var start = () => host.App.StartAsync();

        (await start.Should().ThrowAsync<OptionsValidationException>()).Which.Message.Should().Contain("Only the configured certificates");
    }

    [Fact]
    public async Task AnAdditionalFlowFailsStartup()
    {
        await using var host = await IdentityHost.StartAsync(start: false,
            services: services => services.AddOpenIddict().AddServer(server => server.AllowPasswordFlow()));

        var start = () => host.App.StartAsync();

        (await start.Should().ThrowAsync<OptionsValidationException>()).Which.Message.Should().Contain("'password'");
    }

    [Fact]
    public async Task DevelopmentUsesDevelopmentCertificates()
    {
        await using var host = await IdentityHost.StartAsync(environment: "Development", certificates: false);

        (await host.ClientCredentialsAsync()).Status.Should().Be(HttpStatusCode.OK);
    }
}
