using System.Data.Common;
using System.Net;
using LanguageExt;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using NEvo.Audit;
using NEvo.Audit.EntityFramework;
using NEvo.ExampleApp.Identity.Api;
using NEvo.Transactions;
using static NEvo.Iam.Identity.Tests.AccountHost;

namespace NEvo.Iam.Identity.Tests;

/// <summary>The sign-in commit contract (architecture §7b: T6, T19, T20, T26), on a SQLite file database.</summary>
public sealed class SignInTests
{
    private const string Manage = "iam.access.manage";

    private static Task<IdentityHost> StartAsync(ShiftedClock? clock = null, params (string, string)[] settings)
        => IdentityHost.StartAsync(services: s => { if (clock is not null) s.AddSingleton<TimeProvider>(clock); }, settings: settings);

    private static async Task<HttpStatusCode> AuthorizeStatusAsync(IdentityHost host, string cookie, bool expectCode)
    {
        var response = await host.GetAsync(IdentityHost.AuthorizePath(IdentityHost.Pkce().Challenge), cookie);
        response.Headers.Location!.ToString().Contains("code=", StringComparison.Ordinal).Should().Be(expectCode);
        return response.StatusCode;
    }

    [Fact]
    public async Task PasswordSignIn_Succeeds_WithAuditAndApplicationCookie()
    {
        await using var host = await StartAsync();
        var alice = await host.CreateUserAsync("alice");
        var browser = new Browser(host);

        Value(await browser.PasswordAsync("alice")).Should().Be(IamSignInResult.Succeeded);

        browser.Cookies.Keys.Should().BeEquivalentTo(Browser.Application);
        browser.Written.Single().Should().ContainEquivalentOf("httponly").And.ContainEquivalentOf("secure");
        await AuthorizeStatusAsync(host, browser.Header, expectCode: true);
        host.Audits().Should().ContainSingle(a => a.Action == "authentication.succeeded" && a.Target == "user:" + alice.Id
                                                                                        && a.ActorId == alice.Id);

        Value(await browser.CallAsync(s => s.GetRequiredService<IIamSignInService>().SignOutAsync(default)).ContinueWith(t => t.Result))
            .Should().Be(Unit.Default);
        browser.Cookies.Should().BeEmpty();
        host.Audits().Should().ContainSingle(a => a.Action == "authentication.signed-out");
    }

    [Fact]
    public async Task T6_AWrongPasswordCommitsTheCounterWithItsDeniedRecordAndNothingElse()
    {
        await using var host = await StartAsync();
        var alice = await host.CreateUserAsync("alice");
        var browser = new Browser(host);

        Value(await browser.PasswordAsync("alice", "wrong-password-1")).Should().Be(IamSignInResult.Failed);

        browser.Written.Should().BeEmpty();
        host.User(alice.Id)!.AccessFailedCount.Should().Be(1);
        var records = host.Audits().Where(a => a.Operation == "iam.account.password-sign-in").ToList();
        var record = records.Should().ContainSingle().Subject;
        record.Action.Should().Be("authentication.failed");
        record.Outcome.Should().Be(AuditOutcome.Denied);
        record.Source.Should().Be(AuditRecordSource.Operation);
        record.OperationId.Should().NotBeEmpty();
    }

    [Fact]
    public async Task T6_AnUncertainCommitOfAFailedSignInIsReconciledByItsDeniedRecord()
    {
        await using var host = await StartAsync();
        var alice = await host.CreateUserAsync("alice");
        var browser = new Browser(host);

        host.Spy.FailCommit(committed: true);
        (await browser.PasswordAsync("alice", "wrong-password-1")).IsLeft.Should().BeTrue();

        browser.Written.Should().BeEmpty();
        host.User(alice.Id)!.AccessFailedCount.Should().Be(1);
        host.Audits().Should().ContainSingle(a => a.Action == "authentication.failed");
        host.Audits().Should().NotContain(a => a.Outcome == AuditOutcome.OutcomeUnknown);
    }

    [Fact]
    public async Task T19_LockoutHoldsAcrossScopesAndNoFailureWritesACookie()
    {
        await using var host = await StartAsync();
        var alice = await host.CreateUserAsync("alice");
        var browser = new Browser(host);

        for (var attempt = 1; attempt <= 5; attempt++)
        {
            Value(await browser.PasswordAsync("alice", "wrong-password-1"))
                .Should().Be(attempt < 5 ? IamSignInResult.Failed : IamSignInResult.LockedOut);
            browser.Written.Should().BeEmpty();
            if (attempt < 5)
                host.User(alice.Id)!.AccessFailedCount.Should().Be(attempt);
        }

        host.User(alice.Id)!.LockoutEnd.Should().BeAfter(DateTimeOffset.UtcNow);
        Value(await browser.PasswordAsync("alice")).Should().Be(IamSignInResult.LockedOut);
        browser.Written.Should().BeEmpty();
        Value(await browser.PasswordAsync("nobody")).Should().Be(IamSignInResult.Failed);
        browser.Written.Should().BeEmpty();

        host.Audits().Should().ContainSingle(a => a.Action == "account.locked-out");
        host.Audits().Should().ContainSingle(a => a.Action == "authentication.rejected" && a.ReasonCode == "locked-out");
    }

    [Fact]
    public async Task ADeactivatedAccountIsNotAllowedAndItsStateDoesNotChange()
    {
        await using var host = await StartAsync();
        var alice = await host.CreateUserAsync("alice");
        await host.ChangeUserAsync(alice.Id, (users, user) => { user.IsDeactivated = true; return users.UpdateAsync(user); });
        var browser = new Browser(host);

        Value(await browser.PasswordAsync("alice", "wrong-password-1")).Should().Be(IamSignInResult.NotAllowed);

        browser.Written.Should().BeEmpty();
        host.User(alice.Id)!.AccessFailedCount.Should().Be(0);
        host.Audits().Should().ContainSingle(a => a.Action == "authentication.rejected" && a.ReasonCode == "not-allowed");
    }

    [Theory]
    [InlineData("audit")]
    [InlineData("commit-not-done")]
    [InlineData("commit-done")]
    public async Task T20_AFaultingSuccessfulSignInWritesNoCookie(string fault)
    {
        await using var host = await StartAsync();
        var alice = await host.CreateUserAsync("alice");
        var browser = new Browser(host);
        Value(await browser.PasswordAsync("alice", "wrong-password-1"));

        if (fault == "audit")
            host.Spy.FailAuditInserts();
        else
            host.Spy.FailCommit(fault == "commit-done");
        (await browser.PasswordAsync("alice")).IsLeft.Should().BeTrue();

        browser.Written.Should().BeEmpty();
        if (fault != "commit-done")
            host.User(alice.Id)!.AccessFailedCount.Should().Be(1);
    }

    [Fact]
    public async Task ASignInCommitsIndependentlyOfTheCallersTransaction()
    {
        await using var host = await StartAsync();
        var alice = await host.CreateUserAsync("alice");

        var outer = await new Browser(host).CallAsync(services => services.GetRequiredService<ITransactionalExecutor>().ExecuteAsync<Unit>(
            new TransactionPolicy(StoreKey: IamPersistence.StoreKey),
            async token =>
            {
                Value(await services.GetRequiredService<IIamSignInService>().PasswordSignInAsync("alice", "wrong-password-1", false, token));
                return new InvalidOperationException("The caller rolls back.");
            }));

        outer.IsLeft.Should().BeTrue();
        host.User(alice.Id)!.AccessFailedCount.Should().Be(1);
        host.Audits().Should().ContainSingle(a => a.Action == "authentication.failed");
    }

    [Fact]
    public async Task T26_TheSecondFactorChallengeAuthenticatesNothingAndTheCodeSignsInWithMfa()
    {
        var clock = new ShiftedClock();
        await using var host = await StartAsync(clock);
        var alice = await host.CreateUserAsync("alice");
        var setup = new Browser(host);
        Value(await setup.PasswordAsync("alice"));
        var (key, _) = await setup.EnrollAsync();
        var browser = new Browser(host);

        Value(await browser.PasswordAsync("alice")).Should().Be(IamSignInResult.RequiresTwoFactor);
        browser.Cookies.Keys.Should().BeEquivalentTo(Browser.TwoFactor);
        browser.Written.Single().Should().ContainEquivalentOf("samesite=strict").And.ContainEquivalentOf("httponly");
        await AuthorizeStatusAsync(host, browser.Header, expectCode: false);

        Value(await browser.SecondFactorAsync(Totp.Wrong(key))).Should().Be(IamSignInResult.Failed);
        browser.Written.Should().BeEmpty();
        host.User(alice.Id)!.AccessFailedCount.Should().Be(1);

        host.Spy.FailCommit(committed: false);
        (await browser.SecondFactorAsync(Totp.Code(key, 1))).IsLeft.Should().BeTrue();
        browser.Written.Should().BeEmpty();

        var challenge = browser.Header;
        Value(await browser.SecondFactorAsync(Totp.Code(key, 1))).Should().Be(IamSignInResult.Succeeded);
        browser.Cookies.Keys.Should().BeEquivalentTo(Browser.Application);
        await AuthorizeStatusAsync(host, browser.Header, expectCode: true);
        host.Audits().Should().Contain(a => a.Action == "authentication.succeeded" && a.ReasonCode == "mfa");

        clock.Advance(TimeSpan.FromMinutes(6));
        var late = new Browser(host);
        foreach (var pair in challenge.Split("; ").Select(c => c.Split('=', 2)))
            late.Cookies[pair[0]] = pair[1];
        Value(await late.SecondFactorAsync(Totp.Code(key, 1))).Should().Be(IamSignInResult.Failed);
        late.Written.Should().BeEmpty();
        host.Audits().Should().ContainSingle(a => a.ReasonCode == "no-two-factor-challenge");
    }

    [Fact]
    public async Task T26_TheLoginPagesRunTheTwoSteps()
    {
        await using var host = await StartAsync();
        await host.CreateUserAsync("alice");
        var setup = new Browser(host);
        Value(await setup.PasswordAsync("alice"));
        var (key, _) = await setup.EnrollAsync();
        var client = new FormClient(host.Client);
        var authorize = IdentityHost.AuthorizePath(IdentityHost.Pkce().Challenge);
        var (_, login) = await client.GetAsync(IamLoginPaths.Login + "?ReturnUrl=" + Uri.EscapeDataString(authorize));

        var (_, wrong) = await client.SubmitAsync(login, ("UserName", "alice"), ("Password", "wrong-password-1"));
        var (_, unknown) = await client.SubmitAsync(login, ("UserName", "nobody"), ("Password", "wrong-password-1"));
        WithoutToken(wrong).Should().Be(WithoutToken(unknown));
        LoginPage.Read(wrong).Error.Should().Be("sign-in-failed");

        var (_, second) = await client.SubmitAsync(login, ("UserName", "alice"), ("Password", IdentityHost.Password));
        LoginPage.Read(second).Kind.Should().Be("two-factor");
        LoginPage.Read(second).Error.Should().BeNull();

        var (redirect, _) = await client.SubmitAsync(second, ("Code", Totp.Code(key, 1)));
        redirect.StatusCode.Should().Be(HttpStatusCode.Found);
        redirect.Headers.Location!.OriginalString.Should().Be(authorize);
        var (next, _) = await client.GetAsync(redirect.Headers.Location.OriginalString);
        next.Headers.Location!.ToString().Should().StartWith(IdentityHost.RedirectUri).And.Contain("code=");

        static string WithoutToken(string page)
            => System.Text.RegularExpressions.Regex.Replace(page, "\"__RequestVerificationToken\":\"[^\"]*\"", "");
    }

    [Fact]
    public async Task ASignInReturnsToAnApplicationNextToTheHost()
    {
        await using var host = await IdentityHost.StartAsync(pipeline: app => app.UsePathBase("/iam").UseRouting());
        await host.CreateUserAsync("alice");
        var client = new FormClient(host.Client);
        var (_, login) = await client.GetAsync("/iam" + IamLoginPaths.Login + "?ReturnUrl=%2Fshop%2Forders");

        var (redirect, _) = await client.SubmitAsync(login, ("UserName", "alice"), ("Password", IdentityHost.Password));

        redirect.Headers.Location!.OriginalString.Should().Be("/shop/orders");
    }

    [Theory]
    [InlineData("")]
    [InlineData("?ReturnUrl=https%3A%2F%2Fevil.test")]
    [InlineData("?ReturnUrl=%2F%2Fevil.test")]
    [InlineData("?ReturnUrl=%2F%09%2Fevil.test")]
    public async Task ASignInWithoutAnApplicationEndsAtTheRootOfTheHostBelowItsPathBase(string query)
    {
        await using var host = await IdentityHost.StartAsync(pipeline: app => app.UsePathBase("/iam").UseRouting());
        await host.CreateUserAsync("alice");
        var client = new FormClient(host.Client);
        var (_, login) = await client.GetAsync("/iam" + IamLoginPaths.Login + query);
        login.Should().NotContain("evil");

        var (redirect, _) = await client.SubmitAsync(login, ("UserName", "alice"), ("Password", IdentityHost.Password));

        redirect.StatusCode.Should().Be(HttpStatusCode.Found);
        redirect.Headers.Location!.OriginalString.Should().Be("/iam/");
    }

    [Fact]
    public async Task TheLoginPagesEnrollAPrivilegedAccountAndSignItIn()
    {
        await using var host = await IdentityHost.StartAsync(environment: "Production");
        var boss = await host.CreateUserAsync("boss");
        await host.GrantAsync(boss.Id, Manage);
        var code = await host.AuthorizeEnrollmentAsync(boss.Id);
        var client = new FormClient(host.Client);
        var authorize = IdentityHost.AuthorizePath(IdentityHost.Pkce().Challenge);
        var (_, login) = await client.GetAsync(IamLoginPaths.Login + "?ReturnUrl=" + Uri.EscapeDataString(authorize));

        var (redirect, _) = await client.SubmitAsync(login, ("UserName", "boss"), ("Password", IdentityHost.Password));
        redirect.Headers.Location!.OriginalString.Should().StartWith(IamLoginPaths.Mfa);
        var (_, start) = await client.GetAsync(redirect.Headers.Location.OriginalString);
        var (_, confirm) = await client.SubmitAsync(start, ("AuthorizationCode", code));
        var key = LoginPage.Read(confirm).Text("sharedKey")!;
        LoginPage.Read(confirm).Text("authenticatorUri").Should().StartWith("otpauth://totp/").And.Contain(key);
        var (_, recovery) = await client.SubmitAsync(confirm, ("Code", Totp.Code(key)));

        LoginPage.Read(recovery).Model.GetProperty("recoveryCodes").GetArrayLength().Should().BePositive();
        client.Cookies.Should().NotContainKey(Browser.Application).And.NotContainKey(Browser.Enrollment);
        // The user goes on to the application, which now asks for the password and the code.
        LoginPage.Read(recovery).Model.GetProperty("links").GetProperty("continue").GetString().Should().Be(authorize);
        var (challenge, _) = await client.GetAsync(authorize);
        (_, login) = await client.GetAsync(challenge.Headers.Location!.PathAndQuery);
        var (_, second) = await client.SubmitAsync(login, ("UserName", "boss"), ("Password", IdentityHost.Password));
        var (signedIn, _) = await client.SubmitAsync(second, ("Code", Totp.Code(key, 1)));
        signedIn.StatusCode.Should().Be(HttpStatusCode.Found);
        signedIn.Headers.Location!.OriginalString.Should().Be(authorize);
        client.Cookies.Should().ContainKey(Browser.Application);
    }

    [Fact]
    public async Task TheWayToAForgottenPasswordAndBackKeepsTheReturnAddress()
    {
        await using var host = await IdentityHost.StartAsync(seed: false);
        const string target = "/connect/authorize?client_id=a&state=b";
        var client = new FormClient(host.Client);

        var (_, page) = await client.GetAsync(IamLoginPaths.Login + "?ReturnUrl=" + Uri.EscapeDataString(target));
        (_, page) = await client.GetAsync(Link(page, "forgotPassword"));
        (_, page) = await client.SubmitAsync(page, ("UserName", "nobody"));
        (_, page) = await client.GetAsync(Link(page, "login"));

        LoginPage.Read(page).Model.GetProperty("hidden").GetProperty("ReturnUrl").GetString().Should().Be(target);

        static string Link(string page, string name) => LoginPage.Read(page).Model.GetProperty("links").GetProperty(name).GetString()!;
    }

    [Fact]
    public async Task TheLoginPagesResetAPassword()
    {
        const string newPassword = "An0ther!-Password";
        var sent = new SentResets();
        await using var host = await IdentityHost.StartAsync(
            services: s => s.AddSingleton<Microsoft.AspNetCore.Identity.IEmailSender<IamUser>>(sent));
        await host.CreateUserAsync("alice");
        var client = new FormClient(host.Client);
        var (_, forgot) = await client.GetAsync(IamLoginPaths.ForgotPassword);

        var (_, answer) = await client.SubmitAsync(forgot, ("UserName", "alice"));
        LoginPage.Read(answer).Notice.Should().Be("reset-sent");
        var (userId, token) = sent.Sent.Single();
        var link = $"{IamLoginPaths.ResetPassword}?userId={Uri.EscapeDataString(userId)}&token={Uri.EscapeDataString(token)}";
        var (_, reset) = await client.GetAsync(link);
        var (_, unknown) = await client.GetAsync($"{IamLoginPaths.ResetPassword}?userId=nobody&token={Uri.EscapeDataString(token)}");
        var (_, weak) = await client.SubmitAsync(reset, ("Password", "short"));
        var (_, done) = await client.SubmitAsync(reset, ("Password", newPassword));
        var (_, used) = await client.SubmitAsync(reset, ("Password", newPassword));
        var (_, opened) = await client.GetAsync(link);

        LoginPage.Read(reset).Model.GetProperty("passwordRules").GetProperty("length").GetInt32().Should().Be(12);
        LoginPage.Read(reset).Error.Should().BeNull();
        LoginPage.Read(unknown).Error.Should().Be("reset-link-invalid");
        LoginPage.Read(weak).Error.Should().Be("password-not-changed");
        LoginPage.Read(done).Kind.Should().Be("password-changed");
        LoginPage.Read(used).Error.Should().Be("reset-link-invalid");
        LoginPage.Read(opened).Error.Should().Be("reset-link-invalid");
        Value(await new Browser(host).PasswordAsync("alice", newPassword)).Should().Be(IamSignInResult.Succeeded);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task APasswordSetFromALinkEndsTheSessionOfTheAccountSignedInBefore(bool auditFails)
    {
        const string newPassword = "An0ther!-Password";
        var sent = new SentResets();
        await using var host = await IdentityHost.StartAsync(
            services: s => s.AddSingleton<Microsoft.AspNetCore.Identity.IEmailSender<IamUser>>(sent),
            interceptor: auditFails ? new SignOutAuditFault() : null);
        var admin = await host.CreateUserAsync("admin");
        await host.CreateUserAsync("alice");
        var client = new FormClient(host.Client);
        var (_, login) = await client.GetAsync(IamLoginPaths.Login);
        await client.SubmitAsync(login, ("UserName", "admin"), ("Password", IdentityHost.Password));
        var (_, forgot) = await client.GetAsync(IamLoginPaths.ForgotPassword);
        await client.SubmitAsync(forgot, ("UserName", "alice"));
        var (userId, token) = sent.Sent.Single();

        var (_, reset) = await client.GetAsync(
            $"{IamLoginPaths.ResetPassword}?userId={Uri.EscapeDataString(userId)}&token={Uri.EscapeDataString(token)}");
        var (_, weak) = await client.SubmitAsync(reset, ("Password", "short"));
        LoginPage.Read(weak).Error.Should().Be("password-not-changed");
        client.Cookies.Should().ContainKey(Browser.Application);
        var (_, done) = await client.SubmitAsync(reset, ("Password", newPassword));

        LoginPage.Read(done).Kind.Should().Be("password-changed");
        client.Cookies.Should().NotContainKey(Browser.Application);
        host.Audits().Count(a => a.Action == "authentication.signed-out" && a.Target == "user:" + admin.Id).Should().Be(auditFails ? 0 : 1);
        (_, login) = await client.GetAsync(IamLoginPaths.Login);
        await client.SubmitAsync(login, ("UserName", "alice"), ("Password", newPassword));
        client.Cookies.Should().ContainKey(Browser.Application);
    }

    private sealed class SignOutAuditFault : DbCommandInterceptor
    {
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
            => IsSignOut(command) ? throw new InvalidOperationException("Injected audit fault.") : new(result);

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
            => IsSignOut(command) ? throw new InvalidOperationException("Injected audit fault.") : new(result);

        private static bool IsSignOut(DbCommand command)
            => command.Parameters.Cast<DbParameter>().Any(p => p.Value is "authentication.signed-out");
    }

    [Fact]
    public async Task APostWithoutAntiforgeryIsRejected()
    {
        await using var host = await StartAsync();
        await host.CreateUserAsync("alice");

        foreach (var path in new[] { IamLoginPaths.Login, IamLoginPaths.TwoFactor, IamLoginPaths.ForgotPassword, IamLoginPaths.ResetPassword, IamLoginPaths.Mfa, IamLoginPaths.MfaConfirm })
        {
            var response = await host.Client.PostAsync(path,
                IdentityHost.Form(("UserName", "alice"), ("Password", IdentityHost.Password)));
            response.StatusCode.Should().Be(HttpStatusCode.BadRequest, path);
            response.Headers.Contains("Set-Cookie").Should().BeFalse();
        }

        host.Audits().Should().NotContain(a => a.Operation.StartsWith("iam.account.", StringComparison.Ordinal));
    }

    [Fact]
    public async Task TheAccountRateLimiterRejectsABurstBeforeEvaluatingIt()
    {
        await using var host = await StartAsync(null, ("Iam:Identity:AccountRequestLimit", "3"));
        var alice = await host.CreateUserAsync("alice");
        var browser = new Browser(host);

        for (var i = 0; i < 3; i++)
            Value(await browser.PasswordAsync("alice", "wrong-password-1"));
        var rejected = await browser.PasswordAsync("alice");

        rejected.Match(_ => null, e => e).Should().BeOfType<IamRateLimitExceededException>();
        browser.Written.Should().BeEmpty();
        host.User(alice.Id)!.AccessFailedCount.Should().Be(3);
    }
}
