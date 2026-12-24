using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using NEvo.Authorization;
using NEvo.Authorization.Extensibility;
using static NEvo.Iam.Identity.Tests.AccountHost;

namespace NEvo.Iam.Identity.Tests;

/// <summary>An application permission whose id looks like an IAM one.</summary>
public sealed class ApplicationIamReports : IPermissionDefinition
{
    public static PermissionDescriptor Descriptor { get; } = Permission.Define("iam.reports.read", "Read reports").InGroup("Reports");
}

/// <summary>Self-service, the MFA rule and MFA enrollment (architecture §7a), on a SQLite file database.</summary>
public sealed class AccountSelfServiceTests
{
    private const string Manage = "iam.access.manage";
    private const string NewPassword = "An0ther!-Password";
    private const string BootstrapCode = "bootstrap-enrollment-code-of-32-characters-or-more";

    private static Task<IdentityHost> StartAsync(
        SentResets? sent = null, ShiftedClock? clock = null, string environment = "Testing", params (string, string)[] settings)
        => IdentityHost.StartAsync(environment: environment, settings: settings, services: s =>
        {
            s.AddSingleton<IEmailSender<IamUser>>(sent ?? new SentResets());
            if (clock is not null)
                s.AddSingleton<TimeProvider>(clock);
        });

    private static string Records(IdentityHost host) => JsonSerializer.Serialize(host.Audits());

    [Fact]
    public async Task ChangingThePasswordRefreshesTheSessionAndAWrongOneCounts()
    {
        await using var host = await StartAsync();
        var alice = await host.CreateUserAsync("alice");
        var browser = new Browser(host);
        Value(await browser.PasswordAsync("alice"));
        var session = browser.Header;

        Refusal(await browser.SelfAsync(a => a.ChangePasswordAsync("wrong-password-1", NewPassword, default))).Should().Be("PasswordMismatch");
        browser.Written.Should().BeEmpty();
        host.User(alice.Id)!.AccessFailedCount.Should().Be(1);
        Refusal(await browser.SelfAsync(a => a.ChangePasswordAsync(IdentityHost.Password, "short", default))).Should().NotBeEmpty();

        host.Spy.FailCommit(committed: false);
        (await browser.SelfAsync(a => a.ChangePasswordAsync(IdentityHost.Password, NewPassword, default))).IsLeft.Should().BeTrue();
        browser.Written.Should().BeEmpty();

        Value(await browser.SelfAsync(a => a.ChangePasswordAsync(IdentityHost.Password, NewPassword, default)));

        browser.Header.Should().NotBe(session);
        Value(await new Browser(host).PasswordAsync("alice", NewPassword)).Should().Be(IamSignInResult.Succeeded);
        host.Audits().Should().ContainSingle(a => a.Action == "password.changed");
        Records(host).Should().NotContain(NewPassword).And.NotContain("wrong-password-1");
    }

    [Fact]
    public async Task AResetRequestAnswersTheSameAndATokenWorksOnce()
    {
        var sent = new SentResets();
        await using var host = await StartAsync(sent);
        var alice = await host.CreateUserAsync("alice");
        var browser = new Browser(host);

        var known = await browser.SelfAsync(a => a.RequestPasswordResetAsync("alice@client.test", default));
        var unknown = await browser.SelfAsync(a => a.RequestPasswordResetAsync("nobody", default));

        Value(known).Should().Be(Value(unknown));
        var (userId, token) = sent.Sent.Should().ContainSingle().Subject;
        userId.Should().Be(alice.Id);

        Value(await browser.SelfAsync(a => a.ResetPasswordAsync(userId, token, NewPassword, default)));
        Refusal(await browser.SelfAsync(a => a.ResetPasswordAsync(userId, token, IdentityHost.Password, default))).Should().Be("InvalidToken");
        Refusal(await browser.SelfAsync(a => a.ResetPasswordAsync("nobody", token, NewPassword, default))).Should().Be("InvalidToken");

        browser.Written.Should().BeEmpty();
        Value(await browser.PasswordAsync("alice", NewPassword)).Should().Be(IamSignInResult.Succeeded);
        host.Audits().Should().ContainSingle(a => a.Action == "password.reset");
        Records(host).Should().NotContain(token).And.NotContain(NewPassword);
    }

    [Fact]
    public async Task AnExpiredResetTokenFails()
    {
        var sent = new SentResets();
        await using var host = await StartAsync(sent, settings: ("Iam:Identity:PasswordResetTokenLifetime", "00:00:00.0000001"));
        await host.CreateUserAsync("alice");
        var browser = new Browser(host);
        Value(await browser.SelfAsync(a => a.RequestPasswordResetAsync("alice", default)));
        var (userId, token) = sent.Sent.Single();
        await Task.Delay(20);

        Refusal(await browser.SelfAsync(a => a.ResetPasswordAsync(userId, token, NewPassword, default))).Should().Be("InvalidToken");
    }

    [Fact]
    public async Task MfaEnrollmentRecoveryAndRemovalAreAuditedWithoutCodes()
    {
        await using var host = await StartAsync();
        await host.CreateUserAsync("alice");
        var browser = new Browser(host);
        Value(await browser.PasswordAsync("alice"));
        var enrollment = Value(await browser.BeginAsync());
        Refusal(await browser.CompleteAsync(Totp.Wrong(enrollment.SharedKey))).Should().Be("InvalidCode");
        var recovery = Value(await browser.CompleteAsync(Totp.Code(enrollment.SharedKey)));
        recovery.Should().HaveCount(10);
        Refusal(await browser.BeginAsync()).Should().Be("MfaAlreadyEnrolled");

        var other = new Browser(host);
        Value(await other.PasswordAsync("alice")).Should().Be(IamSignInResult.RequiresTwoFactor);
        Value(await other.SecondFactorAsync(recovery[0])).Should().Be(IamSignInResult.Succeeded);
        var again = new Browser(host);
        Value(await again.PasswordAsync("alice"));
        Value(await again.SecondFactorAsync(recovery[0])).Should().Be(IamSignInResult.Failed);

        Refusal(await other.SelfAsync(a => a.RemoveMfaAsync("000000-wrong", default))).Should().Be("InvalidCode");
        Value(await other.SelfAsync(a => a.RemoveMfaAsync(recovery[1], default)));
        Value(await new Browser(host).PasswordAsync("alice")).Should().Be(IamSignInResult.Succeeded);

        host.Audits().Select(a => a.Action).Should().Contain(
        [
            "mfa.enrollment-started", "mfa.enrollment-failed", "mfa.enrolled", "authentication.recovery-code-used",
            "mfa.removal-failed", "mfa.removed"
        ]);
        var records = Records(host);
        records.Should().NotContain(enrollment.SharedKey);
        foreach (var code in recovery)
            records.Should().NotContain(code);
    }

    [Fact]
    public async Task APrivilegedAccountWithoutASecondFactorGetsNoSessionAndItsEnrollmentCookieIsNothingElse()
    {
        await using var host = await StartAsync(environment: "Production");
        var boss = await host.CreateUserAsync("boss");
        await host.GrantAsync(boss.Id, Manage);
        var browser = new Browser(host);

        Value(await browser.PasswordAsync("boss")).Should().Be(IamSignInResult.MfaEnrollmentRequired);

        browser.Cookies.Keys.Should().BeEquivalentTo(Browser.Enrollment);
        browser.Written.Single().Should().ContainEquivalentOf("samesite=strict").And.ContainEquivalentOf("secure");
        host.Audits().Should().ContainSingle(a => a.ReasonCode == "mfa-enrollment-required");
        var authorize = await host.GetAsync(IdentityHost.AuthorizePath(IdentityHost.Pkce().Challenge), browser.Header);
        authorize.Headers.Location!.ToString().Should().Contain("/Account/Login");
        Refusal(await browser.SelfAsync(a => a.ChangePasswordAsync(IdentityHost.Password, NewPassword, default))).Should().Be("NotSignedIn");
        Refusal(await browser.SelfAsync(a => a.RemoveMfaAsync("000000", default))).Should().Be("NotSignedIn");
        Value(await browser.SecondFactorAsync("000000")).Should().Be(IamSignInResult.Failed);

        // Password possession alone authorizes nothing.
        Refusal(await browser.BeginAsync()).Should().Be("EnrollmentNotAuthorized");
        Refusal(await browser.BeginAsync("made-up")).Should().Be("EnrollmentNotAuthorized");

        var code = await host.AuthorizeEnrollmentAsync(boss.Id);
        var cookie = browser.Cookies[Browser.Enrollment];
        var enrollment = Value(await browser.BeginAsync(code));
        Refusal(await browser.BeginAsync(code)).Should().Be("EnrollmentNotAuthorized", "a code starts one enrollment");
        var recovery = Value(await browser.CompleteAsync(Totp.Code(enrollment.SharedKey)));

        recovery.Should().NotBeEmpty();
        browser.Cookies.Should().BeEmpty("the enrollment never becomes a session");
        browser.Cookies[Browser.Enrollment] = cookie;
        Refusal(await browser.CompleteAsync(Totp.Code(enrollment.SharedKey))).Should().Be("EnrollmentExpired", "a replay");

        var signIn = new Browser(host);
        Value(await signIn.PasswordAsync("boss")).Should().Be(IamSignInResult.RequiresTwoFactor);
        Value(await signIn.SecondFactorAsync(Totp.Code(enrollment.SharedKey, 1))).Should().Be(IamSignInResult.Succeeded);
        host.Audits().Should().ContainSingle(a => a.Action == "mfa.enrollment-authorized" && a.Target == "user:" + boss.Id);
        Records(host).Should().NotContain(code).And.NotContain(enrollment.SharedKey);
    }

    [Fact]
    public async Task APendingEnrollmentEndsOnExpiryAndOnASecurityChange()
    {
        var clock = new ShiftedClock();
        await using var host = await StartAsync(clock: clock);
        var boss = await host.CreateUserAsync("boss");
        await host.GrantAsync(boss.Id, Manage);

        var expired = new Browser(host);
        Value(await expired.PasswordAsync("boss"));
        clock.Advance(TimeSpan.FromMinutes(6));
        Refusal(await expired.BeginAsync()).Should().Be("NotSignedIn");

        var changed = new Browser(host);
        Value(await changed.PasswordAsync("boss"));
        var code = await host.AuthorizeEnrollmentAsync(boss.Id);
        var enrollment = Value(await changed.BeginAsync(code));
        await host.ChangeUserAsync(boss.Id, (users, user) => users.UpdateSecurityStampAsync(user));
        Refusal(await changed.CompleteAsync(Totp.Code(enrollment.SharedKey))).Should().Be("EnrollmentExpired");

        var stale = await host.AuthorizeEnrollmentAsync(boss.Id);
        await host.ChangeUserAsync(boss.Id, (users, user) => users.UpdateSecurityStampAsync(user));
        var after = new Browser(host);
        Value(await after.PasswordAsync("boss"));
        Refusal(await after.BeginAsync(stale)).Should().Be("EnrollmentNotAuthorized");
        host.User(boss.Id)!.TwoFactorEnabled.Should().BeFalse();
    }

    [Fact]
    public async Task TheBootstrapCodeAuthorizesOnlyTheFirstEnrollmentOfTheBootstrapAdministrator()
    {
        await using var host = await StartAsync(environment: "Production", settings:
        [
            ("Iam:Bootstrap:AdministratorSubject", "user:root"),
            ("Iam:Identity:BootstrapMfaEnrollmentCode", BootstrapCode)
        ]);
        await CreateWithIdAsync(host, "root", "root");
        var other = await host.CreateUserAsync("other");
        await host.GrantAsync(other.Id, Manage);

        var intruder = new Browser(host);
        Value(await intruder.PasswordAsync("other")).Should().Be(IamSignInResult.MfaEnrollmentRequired);
        Refusal(await intruder.BeginAsync(BootstrapCode)).Should().Be("EnrollmentNotAuthorized");

        var root = new Browser(host);
        Value(await root.PasswordAsync("root")).Should().Be(IamSignInResult.MfaEnrollmentRequired);
        var (key, recovery) = await root.EnrollAsync(BootstrapCode);

        // Removed again, as an administrative reset would: the password and the old bootstrap code are not enough.
        var signedIn = new Browser(host);
        Value(await signedIn.PasswordAsync("root"));
        Value(await signedIn.SecondFactorAsync(Totp.Code(key, 1)));
        Value(await signedIn.SelfAsync(a => a.RemoveMfaAsync(recovery[0], default)));
        signedIn.Cookies.Should().NotContainKey(Browser.Application);
        var reset = new Browser(host);
        Value(await reset.PasswordAsync("root")).Should().Be(IamSignInResult.MfaEnrollmentRequired);
        Refusal(await reset.BeginAsync(BootstrapCode)).Should().Be("EnrollmentNotAuthorized");
        Refusal(await signedIn.BeginAsync()).Should().Be("NotSignedIn");
    }

    [Fact]
    public async Task AccountsWithoutManagementPermissionsNeedNoSecondFactor()
    {
        await using var host = await IdentityHost.StartAsync(
            services: s => s.AddNevoAuthorization(a => a.AddPermission<ApplicationIamReports>()));
        await host.CreateUserAsync("plain");
        var reporter = await host.CreateUserAsync("reporter");
        await host.GrantAsync(reporter.Id, "iam.reports.read");

        Value(await new Browser(host).PasswordAsync("plain")).Should().Be(IamSignInResult.Succeeded);
        Value(await new Browser(host).PasswordAsync("reporter")).Should().Be(IamSignInResult.Succeeded);
    }

    [Fact]
    public async Task InDevelopmentAPrivilegedAccountNeedsNoSecondFactor()
    {
        await using var host = await StartAsync(environment: "Development");
        var boss = await host.CreateUserAsync("boss");
        await host.GrantAsync(boss.Id, Manage);

        Value(await new Browser(host).PasswordAsync("boss")).Should().Be(IamSignInResult.Succeeded);
    }

    [Fact]
    public async Task ASessionWithoutASecondFactorGetsNoTokenOnceTheAccountNeedsOne()
    {
        await using var host = await StartAsync();
        var alice = await host.CreateUserAsync("alice");
        var tokens = await host.AuthorizationCodeAsync("alice");
        var browser = new Browser(host);
        Value(await browser.PasswordAsync("alice"));

        await host.GrantAsync(alice.Id, Manage);

        (await host.RefreshAsync(tokens.RefreshToken)).Error.Should().Be("invalid_grant");
        var authorize = await host.GetAsync(IdentityHost.AuthorizePath(IdentityHost.Pkce().Challenge), browser.Header);
        authorize.Headers.Location!.ToString().Should().Contain("/Account/Login");
    }

    [Fact]
    public async Task ASecondFactorSessionKeepsItThroughRevalidationAndTokenRefresh()
    {
        await using var host = await IdentityHost.StartAsync(
            services: s => s.Configure<SecurityStampValidatorOptions>(o => o.ValidationInterval = TimeSpan.Zero));
        var boss = await host.CreateUserAsync("boss");
        var setup = new Browser(host);
        Value(await setup.PasswordAsync("boss"));
        var (key, _) = await setup.EnrollAsync();
        await host.GrantAsync(boss.Id, Manage);
        var browser = new Browser(host);
        Value(await browser.PasswordAsync("boss"));
        Value(await browser.SecondFactorAsync(Totp.Code(key, 1)));

        var (verifier, challenge) = IdentityHost.Pkce();
        var authorize = await host.GetAsync(IdentityHost.AuthorizePath(challenge), browser.Header);
        var code = IdentityHost.Query(authorize.Headers.Location!, "code");
        code.Should().NotBeEmpty(authorize.Headers.Location!.ToString());
        var tokens = await host.ExchangeAsync(code, verifier);
        tokens.Status.Should().Be(System.Net.HttpStatusCode.OK, tokens.Body.ToString());
        var refreshed = await host.RefreshAsync(tokens.RefreshToken);

        refreshed.Status.Should().Be(System.Net.HttpStatusCode.OK, refreshed.Body.ToString());
        IdentityHost.Claims(refreshed.AccessToken).GetProperty("amr").ToString().Should().Contain("mfa");
    }

    [Fact]
    public async Task RemovingTheSecondFactorSignsAPrivilegedAccountOut()
    {
        await using var host = await StartAsync(environment: "Production");
        var boss = await host.CreateUserAsync("boss");
        var browser = new Browser(host);
        Value(await browser.PasswordAsync("boss"));
        var (key, recovery) = await browser.EnrollAsync();
        await host.GrantAsync(boss.Id, Manage);
        var signedIn = new Browser(host);
        Value(await signedIn.PasswordAsync("boss"));
        Value(await signedIn.SecondFactorAsync(Totp.Code(key, 1)));

        Value(await signedIn.SelfAsync(a => a.RemoveMfaAsync(recovery[0], default)));

        signedIn.Cookies.Should().BeEmpty();
        Value(await signedIn.PasswordAsync("boss")).Should().Be(IamSignInResult.MfaEnrollmentRequired);
        signedIn.Cookies.Keys.Should().BeEquivalentTo(Browser.Enrollment);
    }

    [Fact]
    public async Task ChangingThePasswordInASessionOlderThanTheGrantEndsIt()
    {
        await using var host = await StartAsync(environment: "Production");
        var boss = await host.CreateUserAsync("boss");
        var browser = new Browser(host);
        Value(await browser.PasswordAsync("boss"));
        await host.GrantAsync(boss.Id, Manage);

        Value(await browser.SelfAsync(a => a.ChangePasswordAsync(IdentityHost.Password, NewPassword, default)));

        browser.Cookies.Should().BeEmpty();
    }

    [Fact]
    public async Task ASessionOlderThanTheGrantCannotEnrollAndSigningInAgainCan()
    {
        await using var host = await StartAsync(environment: "Production");
        var boss = await host.CreateUserAsync("boss");
        var browser = new Browser(host);
        Value(await browser.PasswordAsync("boss"));
        var session = browser.Cookies[Browser.Application];
        await host.GrantAsync(boss.Id, Manage);
        var code = await host.AuthorizeEnrollmentAsync(boss.Id);

        Refusal(await browser.BeginAsync(code)).Should().Be("NotSignedIn");
        browser.Written.Should().BeEmpty();
        host.User(boss.Id)!.TwoFactorEnabled.Should().BeFalse();

        Value(await browser.PasswordAsync("boss")).Should().Be(IamSignInResult.MfaEnrollmentRequired);
        browser.Cookies.Should().NotContainKey(Browser.Application).And.NotContainValue(session);
        await browser.EnrollAsync(code);
        browser.Cookies.Should().BeEmpty();
    }

    [Fact]
    public async Task ASessionWithoutManagementPermissionsIsRefreshedByItsOwnChanges()
    {
        await using var host = await StartAsync(environment: "Production");
        await host.CreateUserAsync("alice");
        var browser = new Browser(host);
        Value(await browser.PasswordAsync("alice"));

        var (_, recovery) = await browser.EnrollAsync();
        browser.Cookies.Keys.Should().BeEquivalentTo(Browser.Application);
        Value(await browser.SelfAsync(a => a.RemoveMfaAsync(recovery[0], default)));

        browser.Cookies.Keys.Should().BeEquivalentTo(Browser.Application);
    }

    [Theory]
    [InlineData("password")]
    [InlineData("lockout")]
    [InlineData("code")]
    public async Task WeakAccountProtectionsFailStartup(string setting)
    {
        var start = () => IdentityHost.StartAsync(
            identity: i => i.ConfigureIdentity(o =>
            {
                if (setting == "password") o.Password.RequiredLength = 4;
                if (setting == "lockout") o.Lockout.MaxFailedAccessAttempts = 1000;
            }),
            settings: setting == "code" ? [("Iam:Identity:BootstrapMfaEnrollmentCode", "short")] : []);

        await start.Should().ThrowAsync<Microsoft.Extensions.Options.OptionsValidationException>();
    }

    private static async Task CreateWithIdAsync(IdentityHost host, string name, string id)
        => IdentityHost.Ok(await host.Operation(async services =>
            (await services.GetRequiredService<UserManager<IamUser>>().CreateAsync(new IamUser(name) { Id = id }, IdentityHost.Password))
                .Succeeded.Should().BeTrue()));
}
