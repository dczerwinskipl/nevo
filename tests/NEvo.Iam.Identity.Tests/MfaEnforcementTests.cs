using System.Data.Common;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
using LanguageExt;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using NEvo.Audit;
using NEvo.Messaging.Cqrs.Commands;
using NEvo.Messaging.Cqrs.Queries;
using NEvo.Web.Authorization;
using static NEvo.Iam.Identity.Tests.AccountHost;

namespace NEvo.Iam.Identity.Tests;

/// <summary>H3, H15 and H16 (architecture §7f): sessions and tokens obtained with the password alone give no management access.</summary>
public sealed class MfaEnforcementTests
{
    private const string Manage = "iam.access.manage";
    private const string MappedClaim = "http://schemas.microsoft.com/claims/authnmethodsreferences";
    private static readonly TimeSpan PastTheInterval = TimeSpan.FromMinutes(31); // Identity's default is 30 minutes

    [Fact]
    public async Task H3_APasswordOnlySessionOfANowPrivilegedAccountEndsAtThePeriodicValidation()
    {
        var clock = new ShiftedClock();
        await using var host = await IdentityHost.StartAsync(services: s => s.AddSingleton<TimeProvider>(clock));
        var alice = await host.CreateUserAsync("alice");
        var boss = await host.CreateUserAsync("boss");
        await host.CreateUserAsync("carol");
        var secondFactor = await SecondFactorSessionAsync(host, boss);
        var privileged = await PasswordSessionAsync(host, "alice");
        var unprivileged = await PasswordSessionAsync(host, "carol");

        await host.GrantAsync(alice.Id, Manage);
        (await SignedInAsync(privileged)).Should().BeTrue("the session is checked at the validation interval only");

        clock.Advance(PastTheInterval);

        (await SignedInAsync(privileged)).Should().BeFalse();
        privileged.Cookies.Should().NotContainKey(Browser.Application);
        (await SignedInAsync(secondFactor)).Should().BeTrue();
        (await SignedInAsync(unprivileged)).Should().BeTrue();
        Value(await privileged.PasswordAsync("alice")).Should().Be(IamSignInResult.MfaEnrollmentRequired);
    }

    [Fact]
    public async Task H3_InDevelopmentThePasswordOnlySessionStays()
    {
        var clock = new ShiftedClock();
        await using var host = await IdentityHost.StartAsync(environment: "Development", services: s => s.AddSingleton<TimeProvider>(clock));
        var alice = await host.CreateUserAsync("alice");
        var session = await PasswordSessionAsync(host, "alice");

        await host.GrantAsync(alice.Id, Manage);
        clock.Advance(PastTheInterval);

        (await SignedInAsync(session)).Should().BeTrue();
    }

    [Fact]
    public async Task H3_WhenTheAccessCannotBeReadTheSessionIsNotAccepted()
    {
        var clock = new ShiftedClock();
        var fault = new AccessReadFault();
        await using var host = await IdentityHost.StartAsync(services: s => s.AddSingleton<TimeProvider>(clock), interceptor: fault);
        await host.CreateUserAsync("alice");
        var session = await PasswordSessionAsync(host, "alice");
        fault.Armed = true;

        clock.Advance(PastTheInterval);

        var validate = () => SignedInAsync(session);
        await validate.Should().ThrowAsync<Exception>().WithMessage("*Injected access read fault*");
    }

    [Fact]
    public async Task H15_APasswordOnlySessionIsDeniedManagementFromTheFirstRequestAfterTheGrant()
    {
        var clock = new ShiftedClock();
        await using var management = await ManagementIdentityHost.StartAsync(services: s =>
        {
            s.AddSingleton<TimeProvider>(clock);
            // This host's management API takes the session cookie.
            s.AddAuthorization(o => o.DefaultPolicy =
                new AuthorizationPolicyBuilder(IdentityConstants.ApplicationScheme).RequireAuthenticatedUser().Build());
            s.Configure<HttpIdentityOptions>(o => o.SubjectClaimType = ClaimTypes.NameIdentifier);
        });
        var host = management.Host;
        var alice = await management.AccountAsync("alice");
        await management.AccountAsync("carol");
        var session = await PasswordSessionAsync(host, "alice");

        await management.Ok(new AssignRole(new SubjectRef("user", "alice"), "iam-administrator", ScopeDto.None, null));
        var denied = management.Failures().Count;

        (await DeactivateAsync(host, session, "carol")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await ListAccountsAsync(host, session)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        management.Failures().Skip(denied).Should().HaveCount(2).And.OnlyContain(a => a.Outcome == AuditOutcome.Denied);
        management.Logs.Text.Should().Contain("the identity has no MFA");

        clock.Advance(PastTheInterval);

        var ended = await ListAccountsAsync(host, session);
        ended.IsSuccessStatusCode.Should().BeFalse();
        ended.Headers.GetValues("Set-Cookie").Should().Contain(c => c.StartsWith(Browser.Application + "=;", StringComparison.Ordinal));

        var code = await host.AuthorizeEnrollmentAsync(alice.Id);
        var browser = new Browser(host);
        Value(await browser.PasswordAsync("alice")).Should().Be(IamSignInResult.MfaEnrollmentRequired);
        var (key, _) = await browser.EnrollAsync(code);
        Value(await browser.PasswordAsync("alice")).Should().Be(IamSignInResult.RequiresTwoFactor);
        Value(await browser.SecondFactorAsync(Totp.Code(key, 1))).Should().Be(IamSignInResult.Succeeded);

        (await ListAccountsAsync(host, browser)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await DeactivateAsync(host, browser, "carol")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task H16_APasswordOnlyTokenGivesNoManagementAccessAtABearerApiWithoutTheIdentityPackage()
    {
        await using var host = await IdentityHost.StartAsync();
        var alice = await host.CreateUserAsync("alice");
        var boss = await host.CreateUserAsync("boss");
        var secondFactor = await SecondFactorSessionAsync(host, boss);

        // Issued before the grant: an access token, a refresh token and a code not yet exchanged.
        var tokens = await host.AuthorizationCodeAsync("alice");
        var session = await PasswordSessionAsync(host, "alice");
        var (verifier, code) = await CodeAsync(host, session);
        foreach (var permission in new[] { "iam.roles.read", "iam.roles.manage" })
        {
            await host.GrantAsync(alice.Id, permission);
            await host.GrantAsync(boss.Id, permission);
        }

        await host.GrantAsync(boss.Id, "iam.accounts.read");

        await using var api = await BearerApi.StartAsync(host.ConnectionString);

        (await api.SendAsync(HttpMethod.Get, tokens.AccessToken)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await api.SendAsync(HttpMethod.Post, tokens.AccessToken)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var authorize = await host.GetAsync(IdentityHost.AuthorizePath(IdentityHost.Pkce().Challenge), session.Header);
        authorize.Headers.Location!.ToString().Should().Contain("/Account/Login");
        (await host.ExchangeAsync(code, verifier)).Error.Should().Be("invalid_grant");
        (await host.RefreshAsync(tokens.RefreshToken)).Error.Should().Be("invalid_grant");

        var (mfaVerifier, mfaCode) = await CodeAsync(host, secondFactor);
        var issued = await host.ExchangeAsync(mfaCode, mfaVerifier);
        issued.Status.Should().Be(HttpStatusCode.OK, issued.Body.ToString());
        var refreshed = await host.RefreshAsync(issued.RefreshToken);
        refreshed.Status.Should().Be(HttpStatusCode.OK, refreshed.Body.ToString());

        foreach (var token in new[] { issued.AccessToken, refreshed.AccessToken })
        {
            IdentityHost.Claims(token).GetProperty("amr").ToString().Should().Contain("mfa");
            var read = await api.SendAsync(HttpMethod.Get, token);
            read.StatusCode.Should().Be(HttpStatusCode.OK, await read.Content.ReadAsStringAsync());
        }

        (await api.SendAsync(HttpMethod.Post, refreshed.AccessToken)).StatusCode.Should().Be(HttpStatusCode.OK);

        // The identity host's own management API reads the same claim through OpenIddict validation.
        using var request = new HttpRequestMessage(HttpMethod.Get, "/iam/accounts");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", refreshed.AccessToken);
        var accounts = await host.Client.SendAsync(request);
        accounts.StatusCode.Should().Be(HttpStatusCode.OK, await accounts.Content.ReadAsStringAsync());
        api.SeenMfaClaimTypes.Should().Equal([MappedClaim], "the JWT handler maps amr by default");
    }

    private static async Task<Browser> PasswordSessionAsync(IdentityHost host, string user)
    {
        var browser = new Browser(host);
        Value(await browser.PasswordAsync(user)).Should().Be(IamSignInResult.Succeeded);
        return browser;
    }

    /// <summary>Enrolls the account while it is unprivileged, then signs it in with the second factor.</summary>
    private static async Task<Browser> SecondFactorSessionAsync(IdentityHost host, IamUser user)
    {
        var setup = await PasswordSessionAsync(host, user.UserName!);
        var (key, _) = await setup.EnrollAsync();
        var browser = new Browser(host);
        Value(await browser.PasswordAsync(user.UserName!));
        Value(await browser.SecondFactorAsync(Totp.Code(key, 1))).Should().Be(IamSignInResult.Succeeded);
        return browser;
    }

    /// <summary>Validates the application cookie as a request does, including the periodic validation.</summary>
    private static Task<bool> SignedInAsync(Browser browser)
        => browser.CallAsync(async services => (await services.GetRequiredService<IHttpContextAccessor>().HttpContext!
            .AuthenticateAsync(IdentityConstants.ApplicationScheme)).Succeeded);

    private static async Task<(string Verifier, string Code)> CodeAsync(IdentityHost host, Browser browser)
    {
        var (verifier, challenge) = IdentityHost.Pkce();
        var response = await host.GetAsync(IdentityHost.AuthorizePath(challenge), browser.Header);
        var code = IdentityHost.Query(response.Headers.Location!, "code");
        code.Should().NotBeEmpty(response.Headers.Location!.ToString());
        return (verifier, code);
    }

    private static Task<HttpResponseMessage> ListAccountsAsync(IdentityHost host, Browser browser)
        => host.GetAsync("/iam/accounts", browser.Header);

    private static async Task<HttpResponseMessage> DeactivateAsync(IdentityHost host, Browser browser, string accountId)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/iam/accounts/deactivate")
        {
            Content = JsonContent.Create(new { accountId })
        };
        request.Headers.Add("Cookie", browser.Header);
        return await host.Client.SendAsync(request);
    }

    /// <summary>Fails the read of the stored grants, once armed.</summary>
    private sealed class AccessReadFault : DbCommandInterceptor
    {
        public bool Armed { get; set; }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
            => Armed && command.CommandText.Contains("DirectGrants", StringComparison.Ordinal)
                ? throw new InvalidOperationException("Injected access read fault.")
                : new(result);
    }

    /// <summary>
    /// A resource server with embedded NEvo.Iam and without NEvo.Iam.Identity, on the same store. It validates the access token
    /// with the JWT handler and its default inbound claim mapping.
    /// </summary>
    private sealed class BearerApi : IAsyncDisposable
    {
        private const string Scheme = "jwt";

        private WebApplication _app = default!;
        private HttpClient _client = default!;

        public System.Collections.Generic.HashSet<string> SeenMfaClaimTypes { get; } = [];

        public static async Task<BearerApi> StartAsync(string connectionString)
        {
            var api = new BearerApi();
            var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Testing" });
            builder.WithoutSettingsFiles();
            builder.WebHost.UseTestServer();
            builder.Logging.ClearProviders();
            builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["Iam:ApplicationSource"] = "orders" });

            var services = builder.Services;
            services.AddMessages();
            services.AddCommands();
            services.AddQueries();
            services.AddTransactionalMessaging();
            services.AddEntityFrameworkMessageTransactions();
            services.AddNevoIam(builder.Configuration, iam => iam.UseDbContext(options => options
                .UseSqlite(connectionString).AddInterceptors(new DeferredBegin())
                .ConfigureWarnings(w => w.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning))));
            services.AddNevoAuthorization(a => a.UseNevoIam().AddMessageAuthorization().AddHttpIdentity());
            services.Configure<HttpIdentityOptions>(o => o.SubjectClaimType = ClaimTypes.NameIdentifier);
            services.AddAuthentication(Scheme).AddScheme<AuthenticationSchemeOptions, DefaultMappingJwtHandler>(Scheme, _ => { });
            services.AddAuthorization();

            var app = api._app = builder.Build();
            app.UseAuthentication();
            app.UseAuthorization();
            app.MapGet("/roles", async (HttpContext context, IQueryDispatcher queries) =>
            {
                api.Seen(context.User);
                return (await queries.DispatchAsync(new GetRoles(), context.RequestAborted))
                    .Match(Right: _ => Results.Ok(), Left: Refused);
            }).RequireAuthorization();
            app.MapPost("/roles", async (HttpContext context, ICommandDispatcher commands) =>
                (await commands.DispatchAsync(new CreateRole("from-api", "From the API", []), context.RequestAborted))
                    .Match(Right: _ => Results.Ok(), Left: Refused)).RequireAuthorization();

            await app.StartAsync();
            api._client = app.GetTestServer().CreateClient();
            return api;
        }

        public async Task<HttpResponseMessage> SendAsync(HttpMethod method, string token)
        {
            using var request = new HttpRequestMessage(method, "/roles");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            return await _client.SendAsync(request);
        }

        public async ValueTask DisposeAsync()
        {
            _client.Dispose();
            await _app.DisposeAsync();
        }

        private void Seen(ClaimsPrincipal user)
        {
            foreach (var claim in user.Claims.Where(c => c.Value == "mfa"))
                SeenMfaClaimTypes.Add(claim.Type);
        }

        private static IResult Refused(Exception exception)
            => Results.Problem(exception.Message, statusCode: exception is UnauthorizedAccessException ? 403 : 500);
    }

    private sealed class DefaultMappingJwtHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var header = Request.Headers.Authorization.ToString();
            if (!header.StartsWith("Bearer ", StringComparison.Ordinal))
                return Task.FromResult(AuthenticateResult.NoResult());

            var principal = new JwtSecurityTokenHandler().ValidateToken(header["Bearer ".Length..], new TokenValidationParameters
            {
                IssuerSigningKey = new X509SecurityKey(IdentityHost.Signing),
                ValidateIssuer = false,
                ValidAudience = "orders-api"
            }, out _);
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, Scheme.Name)));
        }
    }
}
