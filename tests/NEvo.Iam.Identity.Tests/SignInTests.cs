using System.Net;
using LanguageExt;
using Microsoft.AspNetCore.Http;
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
        (await browser.SecondFactorAsync(Totp.Code(key))).IsLeft.Should().BeTrue();
        browser.Written.Should().BeEmpty();

        var challenge = browser.Header;
        Value(await browser.SecondFactorAsync(Totp.Code(key))).Should().Be(IamSignInResult.Succeeded);
        browser.Cookies.Keys.Should().BeEquivalentTo(Browser.Application);
        await AuthorizeStatusAsync(host, browser.Header, expectCode: true);
        host.Audits().Should().Contain(a => a.Action == "authentication.succeeded" && a.ReasonCode == "mfa");

        clock.Advance(TimeSpan.FromMinutes(6));
        var late = new Browser(host);
        foreach (var pair in challenge.Split("; ").Select(c => c.Split('=', 2)))
            late.Cookies[pair[0]] = pair[1];
        Value(await late.SecondFactorAsync(Totp.Code(key))).Should().Be(IamSignInResult.Failed);
        late.Written.Should().BeEmpty();
        host.Audits().Should().ContainSingle(a => a.ReasonCode == "no-two-factor-challenge");
    }

    [Fact]
    public async Task T26_TheReferenceUiRunsTheTwoSteps()
    {
        await using var host = await StartAsync();
        await host.CreateUserAsync("alice");
        var setup = new Browser(host);
        Value(await setup.PasswordAsync("alice"));
        var (key, _) = await setup.EnrollAsync();
        var client = new FormClient(host.Client);
        var authorize = IdentityHost.AuthorizePath(IdentityHost.Pkce().Challenge);
        var (_, login) = await client.GetAsync(LoginUi.Login + "?ReturnUrl=" + Uri.EscapeDataString(authorize));

        var (_, wrong) = await client.SubmitAsync(login, ("UserName", "alice"), ("Password", "wrong-password-1"));
        var (_, unknown) = await client.SubmitAsync(login, ("UserName", "nobody"), ("Password", "wrong-password-1"));
        WithoutToken(wrong).Should().Be(WithoutToken(unknown)).And.Contain(LoginUi.SignInFailed);

        var (_, second) = await client.SubmitAsync(login, ("UserName", "alice"), ("Password", IdentityHost.Password));
        second.Should().Contain("Second factor").And.NotContain(LoginUi.SignInFailed);

        var (redirect, _) = await client.SubmitAsync(second, ("Code", Totp.Code(key)));
        redirect.StatusCode.Should().Be(HttpStatusCode.Found);
        redirect.Headers.Location!.OriginalString.Should().Be(authorize);
        var (next, _) = await client.GetAsync(redirect.Headers.Location.OriginalString);
        next.Headers.Location!.ToString().Should().StartWith(IdentityHost.RedirectUri).And.Contain("code=");

        static string WithoutToken(string page)
            => System.Text.RegularExpressions.Regex.Replace(page, "type=\"hidden\" name=\"__[^>]*>", "");
    }

    [Fact]
    public async Task TheReferenceUiEnrollsAPrivilegedAccountAndSignsItIn()
    {
        await using var host = await IdentityHost.StartAsync(environment: "Production");
        var boss = await host.CreateUserAsync("boss");
        await host.GrantAsync(boss.Id, Manage);
        var code = await host.AuthorizeEnrollmentAsync(boss.Id);
        var client = new FormClient(host.Client);
        var (_, login) = await client.GetAsync(LoginUi.Login);

        var (redirect, _) = await client.SubmitAsync(login, ("UserName", "boss"), ("Password", IdentityHost.Password));
        redirect.Headers.Location!.OriginalString.Should().Be(LoginUi.Mfa);
        var (_, start) = await client.GetAsync(LoginUi.Mfa);
        var (_, confirm) = await client.SubmitAsync(start, ("AuthorizationCode", code));
        var key = System.Text.RegularExpressions.Regex.Match(confirm, "id=\"shared-key\">([A-Z2-7]+)<").Groups[1].Value;
        var (_, recovery) = await client.SubmitAsync(confirm, ("Code", Totp.Code(key)));

        recovery.Should().Contain("Recovery codes");
        client.Cookies.Should().NotContainKey(Browser.Application).And.NotContainKey(Browser.Enrollment);
        (_, login) = await client.GetAsync(LoginUi.Login);
        var (_, second) = await client.SubmitAsync(login, ("UserName", "boss"), ("Password", IdentityHost.Password));
        var (signedIn, _) = await client.SubmitAsync(second, ("Code", Totp.Code(key)));
        signedIn.StatusCode.Should().Be(HttpStatusCode.Found);
        client.Cookies.Should().ContainKey(Browser.Application);
    }

    [Fact]
    public async Task TheReferenceUiResetsAPassword()
    {
        const string newPassword = "An0ther!-Password";
        var sent = new SentResets();
        await using var host = await IdentityHost.StartAsync(
            services: s => s.AddSingleton<Microsoft.AspNetCore.Identity.IEmailSender<IamUser>>(sent));
        await host.CreateUserAsync("alice");
        var client = new FormClient(host.Client);
        var (_, forgot) = await client.GetAsync(LoginUi.ForgotPassword);

        var (_, answer) = await client.SubmitAsync(forgot, ("UserName", "alice"));
        answer.Should().Contain("If the account exists");
        var (userId, token) = sent.Sent.Single();
        var (_, reset) = await client.GetAsync(
            $"{LoginUi.ResetPassword}?userId={Uri.EscapeDataString(userId)}&token={Uri.EscapeDataString(token)}");
        var (_, done) = await client.SubmitAsync(reset, ("Password", newPassword));

        done.Should().Contain("Your password was changed.");
        Value(await new Browser(host).PasswordAsync("alice", newPassword)).Should().Be(IamSignInResult.Succeeded);
    }

    [Fact]
    public async Task APostWithoutAntiforgeryIsRejected()
    {
        await using var host = await StartAsync();
        await host.CreateUserAsync("alice");

        foreach (var path in new[] { LoginUi.Login, LoginUi.TwoFactor, LoginUi.ForgotPassword, LoginUi.ResetPassword, LoginUi.Mfa, LoginUi.MfaConfirm })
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
