using LanguageExt;
using NEvo.Iam.Tests;
using static NEvo.Iam.Identity.Tests.AccountHost;

namespace NEvo.Iam.Identity.Tests;

/// <summary>A code of the authenticator is accepted once (RFC 6238 §5.2), by whichever operation and instance.</summary>
public sealed class TotpReuseTests
{
    [Fact]
    public async Task TheCodeThatCompletedTheEnrollmentDoesNotSignIn()
    {
        await using var host = await IdentityHost.StartAsync();
        var (key, used) = await EnrolledAsync(host);
        var browser = await ChallengedAsync(host);

        Value(await browser.SecondFactorAsync(used)).Should().Be(IamSignInResult.Failed);

        browser.Cookies.Keys.Should().BeEquivalentTo(Browser.TwoFactor);
        Value(await browser.SecondFactorAsync(Totp.Code(key, 1))).Should().Be(IamSignInResult.Succeeded);
    }

    [Fact]
    public async Task AfterASignInNeitherItsCodeNorAnEarlierOneIsAccepted()
    {
        await using var host = await IdentityHost.StartAsync();
        var (key, _) = await EnrolledAsync(host, stepsAhead: -1);
        var (earlier, used, later) = (Totp.Code(key), Totp.Code(key, 1), Totp.Code(key, 2));
        Value(await (await ChallengedAsync(host)).SecondFactorAsync(used)).Should().Be(IamSignInResult.Succeeded);

        Value(await (await ChallengedAsync(host)).SecondFactorAsync(used)).Should().Be(IamSignInResult.Failed);
        Value(await (await ChallengedAsync(host)).SecondFactorAsync(earlier)).Should().Be(IamSignInResult.Failed, "it was never used, but is earlier");

        Value(await (await ChallengedAsync(host)).SecondFactorAsync(later)).Should().Be(IamSignInResult.Succeeded);
    }

    [Fact]
    public async Task TheCodeOfASignInDoesNotRemoveTheSecondFactor()
    {
        await using var host = await IdentityHost.StartAsync();
        var alice = await host.CreateUserAsync("alice");
        var (key, _) = await EnrollAsync(host);
        var code = Totp.Code(key, 1);
        var browser = await ChallengedAsync(host);
        Value(await browser.SecondFactorAsync(code)).Should().Be(IamSignInResult.Succeeded);

        Refusal(await browser.SelfAsync(a => a.RemoveMfaAsync(code, default))).Should().Be("InvalidCode");

        host.User(alice.Id)!.TwoFactorEnabled.Should().BeTrue();
        host.Audits().Should().ContainSingle(a => a.Action == "mfa.removal-failed" && a.ReasonCode == "code-already-used");
        Value(await browser.SelfAsync(a => a.RemoveMfaAsync(Totp.Code(key, 2), default)));
    }

    [Fact]
    public async Task ARepeatedCodeIsAuditedAndDoesNotCountTowardsTheLockout()
    {
        await using var host = await IdentityHost.StartAsync();
        var alice = await host.CreateUserAsync("alice");
        var (key, used) = await EnrollAsync(host);
        var browser = await ChallengedAsync(host);

        for (var attempt = 0; attempt < 6; attempt++)
            Value(await browser.SecondFactorAsync(used)).Should().Be(IamSignInResult.Failed);

        host.User(alice.Id)!.AccessFailedCount.Should().Be(0);
        host.Audits().Where(a => a.Action == "authentication.failed" && a.ReasonCode == "code-already-used").Should().HaveCount(6);
        Value(await browser.SecondFactorAsync(Totp.Code(key, 1))).Should().Be(IamSignInResult.Succeeded);
    }

    [Fact]
    public async Task ANewKeyStartsWithoutAUsedCode()
    {
        await using var host = await IdentityHost.StartAsync();
        var (key, _) = await EnrolledAsync(host);
        var browser = await ChallengedAsync(host);
        Value(await browser.SecondFactorAsync(Totp.Code(key, 1)));
        Value(await browser.SelfAsync(a => a.RemoveMfaAsync(Totp.Code(key, 2), default)));

        // An earlier step than the last one used with the old key.
        var (next, _) = await browser.EnrollAsync();

        next.Should().NotBe(key);
        Value(await (await ChallengedAsync(host)).SecondFactorAsync(Totp.Code(next, 1))).Should().Be(IamSignInResult.Succeeded);
    }

    [Fact]
    public async Task ASignInThatDoesNotCommitLeavesItsCodeUnused()
    {
        await using var host = await IdentityHost.StartAsync();
        var (key, _) = await EnrolledAsync(host);
        var browser = await ChallengedAsync(host);
        var code = Totp.Code(key, 1);
        host.Spy.FailCommit(committed: false);
        (await browser.SecondFactorAsync(code)).IsLeft.Should().BeTrue();

        Value(await browser.SecondFactorAsync(code)).Should().Be(IamSignInResult.Succeeded);
    }

    [Fact]
    public async Task ACodeUsedAtOneInstanceIsUsedAtAnotherAndAfterARestart()
    {
        await using var first = await IdentityHost.StartAsync();
        await using var second = await IdentityHost.StartAsync(database: first.DatabaseFile, seed: false);
        second.KeepDatabase = true;
        var (key, _) = await EnrolledAsync(first);
        var code = Totp.Code(key, 1);
        var waiting = await ChallengedAsync(second);
        Value(await (await ChallengedAsync(first)).SecondFactorAsync(code)).Should().Be(IamSignInResult.Succeeded);

        Value(await waiting.SecondFactorAsync(code)).Should().Be(IamSignInResult.Failed);

        await using var restarted = await IdentityHost.StartAsync(database: first.DatabaseFile, seed: false);
        restarted.KeepDatabase = true;
        Value(await (await ChallengedAsync(restarted)).SecondFactorAsync(code)).Should().Be(IamSignInResult.Failed);
    }

    [SqlServerTheory]
    [InlineData("enrollment and enrollment")]
    [InlineData("sign-in and sign-in")]
    [InlineData("sign-in and removal")]
    [Trait("Category", "SqlServer")]
    public async Task OfTwoUsesAtOnceAtTwoInstancesExactlyOneSucceeds(string uses)
    {
        await using var database = await SqlServerDatabase.CreateAsync();
        var barrier = new TokenWriteBarrier("TotpLastStep");
        await using var one = await IdentityHost.StartAsync(sqlServer: database.ConnectionString, interceptor: barrier);
        await using var two = await IdentityHost.StartAsync(sqlServer: database.ConnectionString, interceptor: barrier, seed: false);
        var alice = await one.CreateUserAsync("alice");
        Browser first = new(one), second = new(two);
        Value(await first.PasswordAsync("alice")).Should().Be(IamSignInResult.Succeeded);
        var key = Value(await first.BeginAsync()).SharedKey;
        var code = Totp.Code(key, 1);

        Task<bool>[] both;
        if (uses == "enrollment and enrollment")
        {
            // Two requests of the same session: the second instance reads the cookie of the first.
            var repeated = new Browser(one);
            foreach (var (name, value) in first.Cookies)
                repeated.Cookies[name] = value;
            barrier.Arm();
            both = [SucceedsAsync(first.CompleteAsync(code)), SucceedsAsync(repeated.CompleteAsync(code))];
        }
        else
        {
            Value(await first.CompleteAsync(Totp.Code(key)));
            Value(await second.PasswordAsync("alice")).Should().Be(IamSignInResult.RequiresTwoFactor);
            var other = await ChallengedAsync(one);
            barrier.Arm();
            both =
            [
                SignsInAsync(second.SecondFactorAsync(code)),
                uses == "sign-in and removal"
                    ? SucceedsAsync(first.SelfAsync(a => a.RemoveMfaAsync(code, default)))
                    : SignsInAsync(other.SecondFactorAsync(code))
            ];
        }

        var results = await Task.WhenAll(both);

        barrier.Arrived.Should().Be(2, "both had read the code as unused");
        results.Count(succeeded => succeeded).Should().Be(1);
        one.User(alice.Id)!.AccessFailedCount.Should().Be(0);

        static async Task<bool> SucceedsAsync<T>(Task<Either<Exception, T>> use) => (await use).IsRight;

        static async Task<bool> SignsInAsync(Task<Either<Exception, IamSignInResult>> use)
            => (await use).Match(r => r == IamSignInResult.Succeeded, _ => false);
    }

    private static async Task<(string Key, string UsedCode)> EnrolledAsync(IdentityHost host, int stepsAhead = 0)
    {
        await host.CreateUserAsync("alice");
        return await EnrollAsync(host, stepsAhead);
    }

    private static async Task<(string Key, string UsedCode)> EnrollAsync(IdentityHost host, int stepsAhead = 0)
    {
        var browser = new Browser(host);
        Value(await browser.PasswordAsync("alice")).Should().Be(IamSignInResult.Succeeded);
        var key = Value(await browser.BeginAsync()).SharedKey;
        var code = Totp.Code(key, stepsAhead);
        Value(await browser.CompleteAsync(code));
        return (key, code);
    }

    /// <summary>A browser that has entered the password and is asked for the code.</summary>
    private static async Task<Browser> ChallengedAsync(IdentityHost host)
    {
        var browser = new Browser(host);
        Value(await browser.PasswordAsync("alice")).Should().Be(IamSignInResult.RequiresTwoFactor);
        return browser;
    }
}
