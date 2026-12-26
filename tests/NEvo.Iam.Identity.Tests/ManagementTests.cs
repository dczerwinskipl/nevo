using System.Net.Http.Json;
using System.ComponentModel.DataAnnotations;
using System.Diagnostics.Metrics;
using System.Net;
using System.Text.Json;
using LanguageExt;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using NEvo.Audit;
using NEvo.Authorization;
using NEvo.Iam.Management;
using NEvo.Iam.Tests;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Commands;
using OpenIddict.Abstractions;
using static NEvo.Iam.Identity.Tests.ManagementIdentityHost;

namespace NEvo.Iam.Identity.Tests;

/// <summary>Account and client management (architecture §7a, §7b, §7c, §7d), over SQLite file databases.</summary>
public sealed class ManagementTests
{
    private const string Helpdesk = "service:helpdesk";
    private const string NewPassword = "Another-Pa55word!";

    private static Exception Error(Either<Exception, Unit> result) => IdentityHost.Error(result);

    private static async Task<Either<Exception, IamSignInResult>> SignIn(IdentityHost host, string user, string password = IdentityHost.Password)
        => await new Browser(host).PasswordAsync(user, password);

    private static Task<Either<Exception, Unit>> Reset(IdentityHost host, string userId, string token)
        => new Browser(host).SelfAsync(a => a.ResetPasswordAsync(userId, token, NewPassword, default));

    private static List<RoleAssignmentEntity> Assignments(IdentityHost host, string subjectId)
        => host.Read(db => db.Set<RoleAssignmentEntity>().AsNoTracking().Where(a => a.SubjectId == subjectId).ToList());

    private static Task Administrator(ManagementIdentityHost management, string kind, string id)
        => management.Ok(new AssignRole(new SubjectRef(kind, id), "iam-administrator", ScopeDto.None, null));

    // ---- §7b -----------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task T1_AnAccountIsCreatedWithoutAPasswordAndSetsItThroughTheResetLink()
    {
        await using var management = await ManagementIdentityHost.StartAsync();
        var host = management.Host;

        await management.Ok(new CreateAccount("alice", "alice", "alice@client.test"));

        host.User("alice")!.PasswordHash.Should().BeNull("there is no default credential");
        var (userId, token) = management.Resets.Sent.Should().ContainSingle().Subject;
        userId.Should().Be("alice");
        AccountHost.Value(await Reset(host, userId, token));
        AccountHost.Value(await SignIn(host, "alice", NewPassword)).Should().Be(IamSignInResult.Succeeded);

        management.Records("account.created").Should().ContainSingle().Which.Target.Should().Be("user:alice");
        management.Records("password.reset").Should().ContainSingle();
        JsonSerializer.Serialize(host.Audits()).Should().NotContain(token);
        management.Logs.Text.Should().NotContain(token);
    }

    [Fact]
    public async Task T1_AnAdministrativeResetStopsTheOldPasswordAndItsTokensAndSendsALink()
    {
        await using var management = await ManagementIdentityHost.StartAsync();
        var host = management.Host;
        await management.AccountAsync("alice");
        var tokens = await host.AuthorizationCodeAsync("alice");

        await management.Ok(new ResetAccountPassword("alice"));

        AccountHost.Value(await SignIn(host, "alice")).Should().Be(IamSignInResult.Failed);
        (await host.RefreshAsync(tokens.RefreshToken)).Error.Should().Be("invalid_grant");
        AccountHost.Value(await Reset(host, "alice", management.Resets.Sent.Single().Token));
        AccountHost.Value(await SignIn(host, "alice", NewPassword)).Should().Be(IamSignInResult.Succeeded);
        management.Records("account.password-reset-initiated").Should().ContainSingle();
    }

    [Fact]
    public async Task WithoutASenderNoAccountIsCreatedOrResetBecauseItWouldHaveNoWayIn()
    {
        await using var management = await ManagementIdentityHost.StartAsync(sender: false);
        await management.AccountAsync("alice");

        Error(await management.As(Root, new CreateAccount("bob", "bob", "bob@client.test"))).Should().BeOfType<ValidationException>();
        Error(await management.As(Root, new ResetAccountPassword("alice"))).Should().BeOfType<ValidationException>();

        management.Host.User("bob").Should().BeNull();
        management.Host.User("alice")!.PasswordHash.Should().NotBeNull();
    }

    [Fact]
    public async Task T3_T5_T6_AFaultingSuccessAuditRollsTheIdentityChangeBackWithOneIndependentFailureRecord()
    {
        await using var management = await ManagementIdentityHost.StartAsync();
        var host = management.Host;
        await management.AccountAsync("alice");
        var tokens = await host.AuthorizationCodeAsync("alice");
        var before = host.User("alice")!;

        (string Operation, Command Command)[] commands =
        [
            ("iam.accounts.create", new CreateAccount("bob", "bob", "bob@client.test")),
            ("iam.accounts.reset-password", new ResetAccountPassword("alice")),
            ("iam.accounts.deactivate", new DeactivateAccount("alice")),
            ("iam.accounts.delete", new DeleteAccount("alice"))
        ];
        foreach (var (operation, command) in commands)
        {
            var known = management.Failures().Count;
            host.Spy.FailAuditInserts();

            (await management.As(Root, command)).IsLeft.Should().BeTrue(operation);

            var failure = management.Failures().Skip(known).Should().ContainSingle(operation).Subject;
            failure.Outcome.Should().Be(AuditOutcome.Failed);
            failure.ReasonCode.Should().Be("audit-write-failed");
            failure.Operation.Should().Be(operation);
        }

        host.User("bob").Should().BeNull();
        var after = host.User("alice")!;
        after.Should().BeEquivalentTo(before);
        host.Tokens().Should().NotContain(t => t.Status == OpenIddictConstants.Statuses.Revoked);
        management.Resets.Sent.Should().BeEmpty("a rolled back command sends nothing");
        host.Audits().Should().NotContain(a => a.Outcome == AuditOutcome.Succeeded && a.Action.StartsWith("account.", StringComparison.Ordinal));
        (await host.RefreshAsync(tokens.RefreshToken)).Status.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task T5_T6_AFaultingSuccessAuditRollsTheClientChangeBack()
    {
        await using var management = await ManagementIdentityHost.StartAsync();
        var host = management.Host;
        const string secret = "rotated-secret-of-thirty-two-characters";

        host.Spy.FailAuditInserts();
        var error = Error(await management.As(Root, new RotateClientSecret(IdentityHost.ServiceClient, secret)));

        (await host.ClientCredentialsAsync()).Status.Should().Be(HttpStatusCode.OK, "the old secret is kept");
        management.Failures().Should().ContainSingle(string.Join(" ## ", management.Failures().Select(f => $"{f.Operation} {f.Action} {f.Outcome} {f.ReasonCode} {f.Source} {f.Details}"))).Which.ReasonCode.Should().Be("audit-write-failed");
        management.Records("client.secret-rotated").Should().BeEmpty();
    }

    [Fact]
    public async Task T6_ADeniedCommandChangesNothingAndLeavesOneRecord()
    {
        await using var management = await ManagementIdentityHost.StartAsync();
        await management.AccountAsync("alice");

        Error(await management.As("user:alice", new DeactivateAccount("root"))).Should().BeOfType<PermissionDeniedException>();

        management.Host.User("root")!.IsDeactivated.Should().BeFalse();
        var record = management.Failures().Should().ContainSingle().Subject;
        record.Outcome.Should().Be(AuditOutcome.Denied);
        record.ActorId.Should().Be("alice");
    }

    [Fact]
    public async Task T10_AnUnavailableFailureStoreKeepsThe403AndIsObservable()
    {
        await using var management = await ManagementIdentityHost.StartAsync();
        var token = await management.ServiceTokenAsync("nobody");
        var errors = 0L;
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, l) =>
        {
            if (instrument.Meter.Name == "NEvo.Audit" && instrument.Name == "nevo.audit.failure_write_errors")
                l.EnableMeasurementEvents(instrument);
        };
        listener.SetMeasurementEventCallback<long>((_, value, _, _) => Interlocked.Add(ref errors, value));
        listener.Start();

        management.Host.Spy.FailAuditInserts();
        var response = await management.SendAsync(HttpMethod.Post, "/iam/accounts/deactivate", token, new { accountId = "root" });

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        management.Failures().Should().BeEmpty();
        management.Logs.Entries.Should().Contain(e => e.Level == LogLevel.Error && e.Message.Contains("Audit failure write failed"));
        errors.Should().BeGreaterThanOrEqualTo(1);
        (await management.AuditHealthAsync()).Should().Be(HealthStatus.Degraded);
    }

    // ---- every operation ------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task EveryOperationNeedsAuthenticationAndItsPermissionAndAuditsItsOutcome()
    {
        await using var management = await ManagementIdentityHost.StartAsync();
        var nobody = await management.ServiceTokenAsync("nobody");
        var manager = await management.ServiceTokenAsync("manager", "iam.accounts.read", "iam.accounts.manage", "iam.clients.manage");
        var account = new { accountId = "carol" };

        (HttpMethod Method, string Path, object? Body, string Operation, string? Action, string? Target)[] operations =
        [
            (HttpMethod.Post, "/iam/accounts", new { accountId = "carol", userName = "carol", email = "carol@client.test" },
                "iam.accounts.create", "account.created", "user:carol"),
            (HttpMethod.Get, "/iam/accounts", null, "iam.accounts.list", null, null),
            (HttpMethod.Get, "/iam/accounts/details?accountId=carol", null, "iam.accounts.get", null, null),
            (HttpMethod.Post, "/iam/accounts/deactivate", account, "iam.accounts.deactivate", "account.deactivated", "user:carol"),
            (HttpMethod.Post, "/iam/accounts/reactivate", account, "iam.accounts.reactivate", "account.reactivated", "user:carol"),
            (HttpMethod.Post, "/iam/accounts/reset-password", account, "iam.accounts.reset-password", "account.password-reset-initiated", "user:carol"),
            (HttpMethod.Post, "/iam/accounts/reset-mfa", account, "iam.accounts.reset-mfa", "account.mfa-reset", "user:carol"),
            (HttpMethod.Post, "/iam/accounts/revoke-sessions", account, "iam.accounts.revoke-sessions", "account.sessions-revoked", "user:carol"),
            (HttpMethod.Post, "/iam/accounts/delete", account, "iam.accounts.delete", "account.deleted", "user:carol"),
            (HttpMethod.Post, "/iam/clients",
                new { clientId = "reports", displayName = "Reports", confidential = true, grantTypes = new[] { "client_credentials" } },
                "iam.clients.register", "client.registered", "reports"),
            (HttpMethod.Post, "/iam/clients/redirect-uris", new { clientId = "web", redirectUris = new[] { "https://client.test/next" } },
                "iam.clients.update-redirect-uris", "client.redirect-uris-changed", "web"),
            (HttpMethod.Post, "/iam/clients/rotate-secret", new { clientId = "reports" }, "iam.clients.rotate-secret", "client.secret-rotated", "reports"),
            (HttpMethod.Get, "/iam/clients", null, "iam.clients.list", null, null),
            (HttpMethod.Post, "/iam/clients/delete", new { clientId = "reports" }, "iam.clients.delete", "client.deleted", "reports")
        ];

        foreach (var (method, path, body, operation, action, target) in operations)
        {
            var records = management.Host.Audits().Count;

            (await management.SendAsync(method, path, null, body)).StatusCode.Should().Be(HttpStatusCode.Unauthorized, operation);
            management.Host.Audits().Should().HaveCount(records, operation);

            (await management.SendAsync(method, path, nobody, body)).StatusCode.Should().Be(HttpStatusCode.Forbidden, operation);
            var denied = management.Host.Audits().Should().HaveCount(records + 1, operation).And.Subject
                .Single(a => a.Operation == operation && a.Outcome == AuditOutcome.Denied && a.ActorId == "nobody");
            denied.ReasonCode.Should().Be("permission-denied");

            var response = await management.SendAsync(method, path, manager, body);
            response.StatusCode.Should().Be(HttpStatusCode.OK, operation + " " + await response.Content.ReadAsStringAsync());
            if (action is null)
                continue;

            var success = management.Records(action).Where(r => r.Target == target).Should().ContainSingle(operation).Subject;
            success.Outcome.Should().Be(AuditOutcome.Succeeded);
            success.ActorKind.Should().Be("service");
            success.ActorId.Should().Be("manager");
            success.Target.Should().Be(target);
            success.Operation.Should().Be(operation);
            success.OperationId.Should().NotBeEmpty();
            success.RecordedAt.Should().BeAfter(DateTimeOffset.UtcNow.AddMinutes(-5));
            success.CorrelationId.Should().NotBeNullOrEmpty();
        }
    }

    [Fact]
    public async Task TheQueriesReturnNoCredentialOrSecret()
    {
        await using var management = await ManagementIdentityHost.StartAsync();
        var manager = await management.ServiceTokenAsync("manager", "iam.accounts.read", "iam.clients.manage");

        var accounts = await (await management.SendAsync(HttpMethod.Get, "/iam/accounts", manager)).Content.ReadAsStringAsync();
        var clients = await (await management.SendAsync(HttpMethod.Get, "/iam/clients", manager)).Content.ReadAsStringAsync();

        accounts.Should().Contain("\"accountId\":\"root\"").And.NotContainAny("passwordHash", "securityStamp", "concurrencyStamp");
        clients.Should().Contain("\"clientId\":\"web\"").And.Contain(IdentityHost.RedirectUri).And.NotContainAny("secret\"", "clientSecret", IdentityHost.Secret);
        var ghost = await management.SendAsync(HttpMethod.Get, "/iam/accounts/details?accountId=ghost", manager);
        ghost.StatusCode.Should().Be(HttpStatusCode.NotFound, await ghost.Content.ReadAsStringAsync());
        Error(await management.As(Root, new DeactivateAccount("ghost"))).Should().BeOfType<ResourceNotFoundException>();
    }

    // ---- revocation and deactivation --------------------------------------------------------------------------------------------

    [Fact]
    public async Task DeactivationBlocksSignInAndRefreshUntilReactivation()
    {
        await using var management = await ManagementIdentityHost.StartAsync();
        var host = management.Host;
        await management.AccountAsync("alice");
        var tokens = await host.AuthorizationCodeAsync("alice");

        await management.Ok(new DeactivateAccount("alice"));

        (await host.RefreshAsync(tokens.RefreshToken)).Error.Should().Be("invalid_grant");
        AccountHost.Value(await SignIn(host, "alice")).Should().NotBe(IamSignInResult.Succeeded);
        host.Tokens().Where(t => t.Subject == "alice").Should().OnlyContain(t => t.Status == OpenIddictConstants.Statuses.Revoked);

        await management.Ok(new ReactivateAccount("alice"));
        AccountHost.Value(await SignIn(host, "alice")).Should().Be(IamSignInResult.Succeeded);
        (await host.RefreshAsync(tokens.RefreshToken)).Error.Should().Be("invalid_grant", "revoked tokens stay revoked");
    }

    [Fact]
    public async Task RevocationInvalidatesRefreshTokensAndSessions()
    {
        await using var management = await ManagementIdentityHost.StartAsync();
        var host = management.Host;
        await management.AccountAsync("alice");
        var tokens = await host.AuthorizationCodeAsync("alice");
        var cookie = await host.CookieAsync("/test/sign-in?user=alice");

        await management.Ok(new RevokeAccountSessions("alice"));

        (await host.RefreshAsync(tokens.RefreshToken)).Error.Should().Be("invalid_grant");
        var authorize = await host.GetAsync(IdentityHost.AuthorizePath(IdentityHost.Pkce().Challenge), cookie);
        authorize.Headers.Location!.ToString().Should().Contain("/Account/Login").And.NotContain("code=");
        host.Authorizations().Where(a => a.Subject == "alice").Should().OnlyContain(a => a.Status == OpenIddictConstants.Statuses.Revoked);
    }

    [Fact]
    public async Task AnMfaResetForcesAPrivilegedAccountToEnrollAgain()
    {
        await using var management = await ManagementIdentityHost.StartAsync();
        var host = management.Host;
        await management.AccountAsync("alice");
        await management.Grant("user:alice", "iam.accounts.read");
        var browser = new Browser(host);
        AccountHost.Value(await browser.PasswordAsync("alice")).Should().Be(IamSignInResult.MfaEnrollmentRequired);
        var (_, recovery) = await browser.EnrollAsync(await host.AuthorizeEnrollmentAsync("alice"));
        AccountHost.Value(await SignIn(host, "alice")).Should().Be(IamSignInResult.RequiresTwoFactor);

        await management.Ok(new ResetAccountMfa("alice"));

        host.User("alice")!.TwoFactorEnabled.Should().BeFalse();
        var again = new Browser(host);
        AccountHost.Value(await again.PasswordAsync("alice")).Should().Be(IamSignInResult.MfaEnrollmentRequired);
        recovery.Should().NotBeEmpty();
        (await again.BeginAsync()).IsLeft.Should().BeTrue("a password alone never enrolls an authenticator");
    }

    // ---- clients -----------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task ARotatedSecretIsReturnedOnceAndIsInNoRecordOrLog()
    {
        await using var management = await ManagementIdentityHost.StartAsync();
        var host = management.Host;
        var manager = await management.ServiceTokenAsync("manager", "iam.clients.manage");

        var registered = await management.SendAsync(HttpMethod.Post, "/iam/clients", manager,
            new { clientId = "reports", displayName = "Reports", confidential = true, grantTypes = new[] { "client_credentials" } });
        var first = JsonDocument.Parse(await registered.Content.ReadAsStringAsync()).RootElement.GetProperty("clientSecret").GetString()!;
        var rotated = await management.SendAsync(HttpMethod.Post, "/iam/clients/rotate-secret", manager, new { clientId = "reports" });
        var second = JsonDocument.Parse(await rotated.Content.ReadAsStringAsync()).RootElement.GetProperty("clientSecret").GetString()!;

        rotated.Headers.CacheControl!.NoStore.Should().BeTrue();
        second.Should().NotBe(first).And.HaveLength(43);
        Task<TokenResponse> With(string secret)
            => host.TokenAsync(("grant_type", "client_credentials"), ("client_id", "reports"), ("client_secret", secret));
        (await With(first)).Error.Should().Be("invalid_client");
        (await With(second)).Status.Should().Be(HttpStatusCode.OK);

        var records = JsonSerializer.Serialize(host.Audits());
        records.Should().NotContain(first).And.NotContain(second);
        management.Logs.Text.Should().NotContain(first).And.NotContain(second);
        new RotateClientSecret("reports", second).ToString().Should().NotContain(second);
    }

    [Fact]
    public async Task AfterARedirectUriChangeTheOldUriIsRejectedAtAuthorize()
    {
        await using var management = await ManagementIdentityHost.StartAsync();
        var host = management.Host;
        await management.AccountAsync("alice");
        var cookie = await host.CookieAsync("/test/sign-in?user=alice");
        var path = IdentityHost.AuthorizePath(IdentityHost.Pkce().Challenge);
        (await host.GetAsync(path, cookie)).Headers.Location!.ToString().Should().StartWith(IdentityHost.RedirectUri);

        await management.Ok(new ChangeClientRedirectUris(IdentityHost.WebClient, ["https://client.test/next"]));

        var rejected = await host.GetAsync(path, cookie);
        rejected.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        rejected.Headers.Location.Should().BeNull();
    }

    [Fact]
    public async Task InvalidClientsAreRejectedAndADeletedClientGetsNoToken()
    {
        await using var management = await ManagementIdentityHost.StartAsync();
        var secret = new string('s', 32);
        Command[] invalid =
        [
            new RegisterClient("a b", "A", null, ["authorization_code"], ["https://a.test/"], null, null),
            new RegisterClient("a", "A", "short", ["client_credentials"], null, null, null),
            new RegisterClient("a", "A", null, ["client_credentials"], null, null, null),
            new RegisterClient("a", "A", null, ["authorization_code"], null, null, null),
            new RegisterClient("a", "A", null, ["password"], null, null, null),
            new RegisterClient("a", "A", null, ["authorization_code"], ["/callback"], null, null),
            new RegisterClient("a", "A", null, ["authorization_code"], ["https://a.test/#x"], null, null),
            new RegisterClient("a", "A", secret, ["client_credentials"], null, null, ["unknown"]),
            new RegisterClient(IdentityHost.WebClient, "A", secret, ["client_credentials"], null, null, null),
            new RotateClientSecret(IdentityHost.WebClient, secret),
            new ChangeClientRedirectUris(IdentityHost.WebClient, ["relative"]),
            new ChangeClientRedirectUris(IdentityHost.WebClient, ["javascript:alert(1)"]),
            new ChangeClientRedirectUris(IdentityHost.WebClient, ["JavaScript:alert(1)"]),
            new ChangeClientRedirectUris(IdentityHost.WebClient, ["data:text/html,x"]),
            new ChangeClientRedirectUris(IdentityHost.WebClient, ["vbscript:x"]),
            new RegisterClient("a", "A", null, ["authorization_code"], ["javascript:alert(1)"], null, null),
            new RegisterClient("a", "A", null, ["authorization_code"], ["https://a.test/"], ["data:text/html,x"], null)
        ];
        foreach (var command in invalid)
            Error(await management.As(Root, command)).Should().BeOfType<ValidationException>(command.ToString());

        // A native application's own scheme stays valid.
        await management.Ok(new RegisterClient("native", "Native", null, ["authorization_code"], ["com.example.app:/callback"], null, null));

        await management.AccountAsync("alice");
        var tokens = await management.Host.AuthorizationCodeAsync("alice");
        (await management.Host.ClientCredentialsAsync()).Status.Should().Be(HttpStatusCode.OK);

        await management.Ok(new DeleteClient(IdentityHost.ServiceClient));
        await management.Ok(new DeleteClient(IdentityHost.WebClient));

        (await management.Host.RefreshAsync(tokens.RefreshToken)).Status.Should().NotBe(HttpStatusCode.OK);
        management.Host.Tokens().Should().BeEmpty();
        management.Host.Authorizations().Should().BeEmpty();

        (await management.Host.ClientCredentialsAsync()).Error.Should().Be("invalid_client");
        Error(await management.As(Root, new DeleteClient(IdentityHost.ServiceClient))).Should().BeAssignableTo<ResourceNotFoundException>();
    }

    // ---- anti-escalation -----------------------------------------------------------------------------------------------------

    [Fact]
    public async Task AManagerCannotManageAPrincipalThatHoldsMoreThanTheManager()
    {
        await using var management = await ManagementIdentityHost.StartAsync();
        var host = management.Host;
        await management.AccountAsync("boss");
        await Administrator(management, "user", "boss");
        await management.Grant(Helpdesk, "iam.accounts.manage", "iam.clients.manage");
        // Grants that wait for an account and for a client that do not exist yet.
        await management.Grant("user:later", "iam.audit.read");
        await management.Grant("service:auditor", "iam.audit.read");
        await management.Grant("service:" + IdentityHost.ServiceClient, "iam.audit.read");
        var before = host.User("boss")!;

        Command[] denied =
        [
            new ResetAccountPassword("boss"), new DeactivateAccount("boss"), new ReactivateAccount("boss"), new DeleteAccount("boss"),
            new ResetAccountMfa("boss"), new RevokeAccountSessions("boss"),
            new CreateAccount("later", "later", "later@client.test"),
            new RegisterClient("auditor", "A", new string('s', 32), ["client_credentials"], null, null, null),
            new RotateClientSecret(IdentityHost.ServiceClient, new string('s', 32)),
            new ChangeClientRedirectUris(IdentityHost.ServiceClient, ["https://client.test/x"]),
            new DeleteClient(IdentityHost.ServiceClient)
        ];
        foreach (var command in denied)
            Error(await management.As(Helpdesk, command)).Should().BeOfType<PermissionDeniedException>(command.ToString());

        host.User("boss").Should().BeEquivalentTo(before);
        host.User("later").Should().BeNull();
        management.Resets.Sent.Should().BeEmpty();
        (await host.ClientCredentialsAsync()).Status.Should().Be(HttpStatusCode.OK);
        management.Failures().Should().HaveCount(denied.Length).And.OnlyContain(a => a.Outcome == AuditOutcome.Denied);

        // The same manager manages an account it covers, and needs no iam.access.manage for one that holds what it holds.
        await management.AccountAsync("peer");
        await management.Grant("user:peer", "iam.accounts.manage");
        await management.Ok(new DeactivateAccount("peer"), Helpdesk);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task APrincipalWithAPermissionThisHostDoesNotRegisterCannotBeManaged(bool throughRole)
    {
        await using var management = await ManagementIdentityHost.StartAsync();
        var host = management.Host;
        await management.AccountAsync("alice");
        await management.Grant(Helpdesk, "iam.accounts.manage", "iam.clients.manage");
        // Written as another host on the same database would: this one does not register the permission.
        string[] subjects = ["user:alice", "service:" + IdentityHost.ServiceClient, "service:auditor"];
        foreach (var subject in subjects)
            await UnregisteredAsync(host, subject, throughRole);
        var before = host.User("alice")!;

        Command[] denied =
        [
            new ResetAccountPassword("alice"), new DeleteAccount("alice"),
            new RotateClientSecret(IdentityHost.ServiceClient, new string('s', 32)),
            new RegisterClient("auditor", "A", new string('s', 32), ["client_credentials"], null, null, null)
        ];
        foreach (var command in denied)
        {
            foreach (var actor in new[] { Helpdesk, Root })
            {
                Error(await management.As(actor, command)).Should().BeOfType<PermissionDeniedException>(command.ToString())
                    .Which.Message.Should().Contain("invoices.approve");
            }
        }

        host.User("alice").Should().BeEquivalentTo(before);
        (await host.ClientCredentialsAsync()).Status.Should().Be(HttpStatusCode.OK);
        management.Failures().Should().HaveCount(2 * denied.Length).And.OnlyContain(a => a.Outcome == AuditOutcome.Denied);

        // Revoking what the host does not know makes the account manageable again.
        if (throughRole)
        {
            var assignment = Assignments(host, "alice").Single().AssignmentId;
            await management.Ok(new RevokeAssignment(assignment.ToString("D")));
        }
        else
        {
            var grant = host.Read(db => db.Set<DirectGrantEntity>().AsNoTracking().Single(g => g.SubjectId == "alice").GrantId);
            await management.Ok(new RevokeGrant(grant.ToString("D")));
        }

        await management.Ok(new ResetAccountPassword("alice"), Helpdesk);
    }

    private static async Task UnregisteredAsync(IdentityHost host, string subject, bool throughRole)
    {
        var parts = subject.Split(':', 2);
        var now = DateTimeOffset.UtcNow;
        IdentityHost.Ok(await host.Operation(async services =>
        {
            var db = services.GetRequiredService<IamDbContext>();
            if (throughRole)
            {
                var roleId = "other-" + parts[1];
                db.Add(new RoleEntity { RoleId = roleId, DisplayName = roleId, CreatedAt = now, UpdatedAt = now });
                db.Add(new RolePermission { RoleId = roleId, PermissionId = "invoices.approve" });
                db.Add(new RoleAssignmentEntity
                {
                    AssignmentId = Guid.NewGuid(), SubjectKind = parts[0], SubjectId = parts[1], RoleId = roleId, CreatedAt = now
                });
            }
            else
            {
                db.Add(new DirectGrantEntity
                {
                    GrantId = Guid.NewGuid(), SubjectKind = parts[0], SubjectId = parts[1], PermissionId = "invoices.approve", CreatedAt = now
                });
            }

            await db.SaveChangesAsync();
        }));
    }

    // SQL Server's default collation ignores case, so "user:Second" is an assignment of account "second".
    [SqlServerFact]
    [Trait("Category", "SqlServer")]
    public async Task TheLastAdministratorIsRecognisedAsTheDatabaseComparesSubjectIds()
    {
        await using var database = await SqlServerDatabase.CreateAsync();
        await using var management = await ManagementIdentityHost.StartAsync(sqlServer: database.ConnectionString);
        var host = management.Host;
        await management.AccountAsync("second");
        await Administrator(management, "user", "Second");

        await management.Ok(new DeactivateAccount("root"), "user:second");

        foreach (var command in new Command[] { new DeactivateAccount("second"), new DeleteAccount("second"), new DeactivateAccount("SECOND") })
            Error(await management.As("user:second", command)).Should().BeOfType<ValidationException>(command.ToString());
        host.User("second")!.IsDeactivated.Should().BeFalse();
    }

    [Fact]
    public async Task ARoleConflictAtAManagementEndpointIs409()
    {
        var stale = new StaleRoleInterceptor();
        await using var management = await ManagementIdentityHost.StartAsync(interceptor: stale);
        await management.AccountAsync("alice");
        await management.Ok(new CreateRole("readers", "Readers", ["iam.accounts.read"]));
        await management.Ok(new AssignRole(new SubjectRef("user", "alice"), "readers", ScopeDto.None, null));
        var token = await management.ServiceTokenAsync("manager", "iam.accounts.read", "iam.accounts.manage");
        stale.Arm();

        var response = await management.SendAsync(HttpMethod.Post, "/iam/accounts/delete", token, new { accountId = "alice" });

        response.StatusCode.Should().Be(HttpStatusCode.Conflict, await response.Content.ReadAsStringAsync());
        // The members of NEvo.Messaging.Web's answer: this package has its own mapping.
        var members = (await response.Content.ReadFromJsonAsync<Dictionary<string, JsonElement>>())!;
        members.Keys.Should().BeEquivalentTo("type", "title", "status", "detail", "nevoOutcome", "nevoCode");
        members["type"].GetString().Should().Be("https://tools.ietf.org/html/rfc9110#section-15.5.10");
        members["title"].GetString().Should().Be("Conflict");
        members["status"].GetInt32().Should().Be(409);
        members["detail"].GetString().Should().Be("Role 'readers' was changed by another operation; nothing was saved. Send the command again.");
        members["nevoOutcome"].GetString().Should().Be("refused");
        members["nevoCode"].GetString().Should().Be("concurrency-conflict");
        management.Host.User("alice").Should().NotBeNull();
    }

    [Fact]
    public void Package_HasNoReferenceToMessagingWeb()
        => typeof(IamUser).Assembly.GetReferencedAssemblies().Should().NotContain(a => a.Name == "NEvo.Messaging.Web");

    [Fact]
    public async Task TheLastAdministratorCannotBeDeactivatedOrDeleted()
    {
        await using var management = await ManagementIdentityHost.StartAsync();
        var host = management.Host;

        Error(await management.As(Root, new DeactivateAccount("root"))).Should().BeOfType<ValidationException>();
        Error(await management.As(Root, new DeleteAccount("root"))).Should().BeOfType<ValidationException>();

        // Holders without a usable account or client do not count.
        await management.AccountAsync("second");
        await Administrator(management, "user", "second");
        await Administrator(management, "user", "ghost");
        await Administrator(management, "service", "unregistered");
        await management.Ok(new DeactivateAccount("second"));
        Error(await management.As(Root, new DeleteAccount("root"))).Should().BeOfType<ValidationException>();

        host.User("root")!.IsDeactivated.Should().BeFalse();
        await management.Ok(new ReactivateAccount("second"));
        await management.Ok(new DeactivateAccount("root"), "user:second");
    }

    [Fact]
    public async Task TheClientThatIsTheLastAdministratorCannotBeDeleted()
    {
        await using var management = await ManagementIdentityHost.StartAsync();
        await management.ServiceTokenAsync("operator");
        await Administrator(management, "service", "operator");
        await management.Ok(new DeleteAccount("root"), "service:operator");

        Error(await management.As("service:operator", new DeleteClient("operator"))).Should().BeOfType<ValidationException>();
    }

    [Fact]
    public async Task DeletingAnAccountRemovesItsAssignmentsAndGrantsAndAdvancesTheRoles()
    {
        await using var management = await ManagementIdentityHost.StartAsync();
        var host = management.Host;
        await management.AccountAsync("alice");
        await management.Ok(new CreateRole("readers", "Readers", ["iam.accounts.read"]));
        await management.Ok(new AssignRole(new SubjectRef("user", "alice"), "readers", ScopeDto.None, null));
        await management.Grant("user:alice", "iam.accounts.manage");
        long Revision() => host.Read(db => db.Set<RoleEntity>().AsNoTracking().Single(r => r.RoleId == "readers").Revision);
        var revision = Revision();

        await management.Ok(new DeleteAccount("alice"));

        host.User("alice").Should().BeNull();
        Assignments(host, "alice").Should().BeEmpty();
        host.Read(db => db.Set<DirectGrantEntity>().AsNoTracking().Count(g => g.SubjectId == "alice")).Should().Be(0);
        Revision().Should().Be(revision + 1);
        management.Records("account.deleted").Should().ContainSingle();
        var deletion = management.Records("account.deleted").Single().OperationId;
        host.Audits().Where(a => a.OperationId == deletion).Should().HaveCount(3);
    }

    [SqlServerFact]
    [Trait("Category", "SqlServer")]
    public async Task TwoAdministratorsDeactivatingEachOtherAtOnceLeaveOneActive()
    {
        await using var database = await SqlServerDatabase.CreateAsync();
        var barrier = new RoleSaveBarrier();
        await using var management = await ManagementIdentityHost.StartAsync(sqlServer: database.ConnectionString, interceptor: barrier);
        var host = management.Host;
        await management.AccountAsync("second");
        await Administrator(management, "user", "second");
        barrier.Arm();

        var results = await Task.WhenAll(
            management.As(Root, new DeactivateAccount("second")),
            management.As("user:second", new DeactivateAccount("root")));

        results.Count(r => r.IsRight).Should().Be(1);
        Error(results.Single(r => r.IsLeft)).Should().BeOfType<IamConcurrencyConflictException>();
        new[] { host.User("root")!, host.User("second")! }.Count(u => !u.IsDeactivated).Should().Be(1);
    }
}
