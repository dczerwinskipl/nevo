using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using NEvo.Iam.Identity.Accounts;
using NEvo.Iam.Management;
using NEvo.Iam.Tests;
using static NEvo.Iam.Identity.Tests.AccountHost;

namespace NEvo.Iam.Identity.Tests;

/// <summary>H1, H2 and H19 (architecture §7f, §7g): the lockout also limits guessing of the second factor and of enrollment codes.</summary>
public sealed class FailureCounterTests
{
    private const int Threshold = 5; // Identity's default

    [Fact]
    public async Task H1_CorrectPasswordsBetweenWrongSecondFactorCodesDoNotResetTheCounter()
    {
        await using var host = await IdentityHost.StartAsync();
        var alice = await host.CreateUserAsync("alice");
        var setup = new Browser(host);
        Value(await setup.PasswordAsync("alice"));
        var (key, _) = await setup.EnrollAsync();

        var browser = new Browser(host);
        async Task<IamSignInResult> WrongCodeAsync(int before)
        {
            Value(await browser.PasswordAsync("alice")).Should().Be(IamSignInResult.RequiresTwoFactor);
            host.User(alice.Id)!.AccessFailedCount.Should().Be(before, "the password alone resets nothing");
            return Value(await browser.SecondFactorAsync(Totp.Wrong(key)));
        }

        (await WrongCodeAsync(0)).Should().Be(IamSignInResult.Failed);
        (await WrongCodeAsync(1)).Should().Be(IamSignInResult.Failed);
        Value(await browser.PasswordAsync("alice"));
        Value(await browser.SecondFactorAsync(Totp.Code(key))).Should().Be(IamSignInResult.Succeeded);
        host.User(alice.Id)!.AccessFailedCount.Should().Be(0, "the whole sign-in succeeded");

        for (var attempt = 0; attempt < Threshold - 1; attempt++)
            (await WrongCodeAsync(attempt)).Should().Be(IamSignInResult.Failed);
        (await WrongCodeAsync(Threshold - 1)).Should().Be(IamSignInResult.LockedOut);

        host.User(alice.Id)!.LockoutEnd.Should().BeAfter(DateTimeOffset.UtcNow);
        Value(await browser.PasswordAsync("alice")).Should().Be(IamSignInResult.LockedOut);
    }

    [Fact]
    public async Task H2_CorrectPasswordsBetweenWrongEnrollmentCodesDoNotResetTheCounter()
    {
        await using var host = await IdentityHost.StartAsync();
        var boss = await host.CreateUserAsync("boss");
        await host.GrantAsync(boss.Id, "iam.access.manage");
        var browser = new Browser(host);

        for (var attempt = 0; attempt < Threshold; attempt++)
        {
            Value(await browser.PasswordAsync("boss")).Should().Be(IamSignInResult.MfaEnrollmentRequired);
            host.User(boss.Id)!.AccessFailedCount.Should().Be(attempt, "the password alone resets nothing");
            Refusal(await browser.BeginAsync("made-up")).Should().Be("EnrollmentNotAuthorized");
        }

        host.User(boss.Id)!.LockoutEnd.Should().BeAfter(DateTimeOffset.UtcNow);
        Value(await browser.PasswordAsync("boss")).Should().Be(IamSignInResult.LockedOut);
    }

    [Fact]
    public async Task H19_WithMfaPasswordChangesBetweenWrongRemovalCodesDoNotResetTheCounter()
    {
        await using var host = await IdentityHost.StartAsync();
        var alice = await host.CreateUserAsync("alice");
        var browser = new Browser(host);
        Value(await browser.PasswordAsync("alice"));
        var (key, _) = await browser.EnrollAsync();
        string[] passwords = [IdentityHost.Password, "Another-Pa55word!"];

        for (var attempt = 0; attempt < Threshold; attempt++)
        {
            Refusal(await browser.SelfAsync(a => a.RemoveMfaAsync(Totp.Wrong(key), default))).Should().Be("InvalidCode");
            if (attempt == Threshold - 1)
                break;
            var (current, next) = (passwords[attempt % 2], passwords[(attempt + 1) % 2]);
            Value(await browser.SelfAsync(a => a.ChangePasswordAsync(current, next, default)));
            host.User(alice.Id)!.AccessFailedCount.Should().Be(attempt + 1, "the password is not the whole proof of an account with MFA");
        }

        host.User(alice.Id)!.LockoutEnd.Should().BeAfter(DateTimeOffset.UtcNow);
        Refusal(await browser.SelfAsync(a => a.RemoveMfaAsync(Totp.Code(key), default))).Should().Be("LockedOut");
        host.User(alice.Id)!.TwoFactorEnabled.Should().BeTrue();
    }

    [Fact]
    public async Task H19_WithoutMfaAPasswordChangeResetsTheCounter()
    {
        await using var host = await IdentityHost.StartAsync();
        var bob = await host.CreateUserAsync("bob");
        var browser = new Browser(host);
        Value(await browser.PasswordAsync("bob"));

        for (var attempt = 1; attempt < Threshold; attempt++)
        {
            Refusal(await browser.SelfAsync(a => a.ChangePasswordAsync("wrong-password-1", "Another-Pa55word!", default))).Should().Be("PasswordMismatch");
            host.User(bob.Id)!.AccessFailedCount.Should().Be(attempt);
        }

        Value(await browser.SelfAsync(a => a.ChangePasswordAsync(IdentityHost.Password, "Another-Pa55word!", default)));
        host.User(bob.Id)!.AccessFailedCount.Should().Be(0);
    }
}

/// <summary>H10 to H14, H21 and H22 (architecture §7f, §7g): MFA recovery with a code returned once to the administrator.</summary>
public sealed class MfaRecoveryTests
{
    private const string Root = ManagementIdentityHost.Root;
    private const string Helpdesk = "user:helpdesk";
    private const string Read = "iam.accounts.read";
    private const string Manage = "iam.accounts.manage";
    private const string NewPassword = "Another-Pa55word!";
    private const string Refused = "EnrollmentNotAuthorized";

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task H10_TheRecoveryFlowWorksAndTheCodeIsInItsOneResponseOnly(bool passwordSteps)
    {
        await using var management = await ManagementIdentityHost.StartAsync();
        var host = management.Host;
        var manager = await management.ServiceTokenAsync("manager", Read, Manage);
        var nobody = await management.ServiceTokenAsync("nobody");
        await PrivilegedAsync(management, "alice");
        var first = new Browser(host);
        Value(await first.PasswordAsync("alice"));
        await first.EnrollAsync(await host.AuthorizeEnrollmentAsync("alice"));

        var password = IdentityHost.Password;
        await management.Ok(new ResetAccountMfa("alice"));
        if (passwordSteps)
        {
            await management.Ok(new ResetAccountPassword("alice"));
            password = NewPassword;
            var token = management.Resets.Sent.Single().Token;
            Value(await new Browser(host).SelfAsync(a => a.ResetPasswordAsync("alice", token, NewPassword, default)));
        }

        const string path = "/iam/accounts/mfa-enrollment-code";
        var body = new { accountId = "alice" };
        (await management.SendAsync(HttpMethod.Post, path, null, body)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await management.SendAsync(HttpMethod.Post, path, nobody, body)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var response = await management.SendAsync(HttpMethod.Post, path, manager, body);

        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        response.Headers.CacheControl!.NoStore.Should().BeTrue();
        var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;
        json.GetProperty("accountId").GetString().Should().Be("alice");
        json.GetProperty("expiresInSeconds").GetInt32().Should().Be(3600);
        var code = json.GetProperty("code").GetString()!;
        code.Should().HaveLength(43);

        var browser = new Browser(host);
        Value(await browser.PasswordAsync("alice", password)).Should().Be(IamSignInResult.MfaEnrollmentRequired);
        var (key, _) = await browser.EnrollAsync(code);
        var signIn = new Browser(host);
        Value(await signIn.PasswordAsync("alice", password)).Should().Be(IamSignInResult.RequiresTwoFactor);
        Value(await signIn.SecondFactorAsync(Totp.Code(key))).Should().Be(IamSignInResult.Succeeded);

        var issued = management.Records("mfa.enrollment-authorized").Where(r => r.ActorId == "manager").Should().ContainSingle().Subject;
        issued.Target.Should().Be("user:alice");
        JsonSerializer.Serialize(issued).Should().Contain("expires");
        JsonSerializer.Serialize(management.Records("mfa.enrollment-started").Last()).Should().Contain("issued").And.Contain("service:manager");

        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(code)));
        var records = JsonSerializer.Serialize(host.Audits());
        records.Should().NotContain(code).And.NotContain(hash);
        management.Logs.Text.Should().NotContain(code).And.NotContain(hash);
        AllStoredText(host).Should().NotContain(code);
        new IssueMfaEnrollmentCode("alice", code).ToString().Should().NotContain(code);
        new MfaEnrollmentCodeResponse("alice", code, 1).ToString().Should().NotContain(code);
    }

    [Fact]
    public async Task H11_AUsedExpiredOrReplacedCodeAndACodeOfAnotherAccountAreRefused()
    {
        var clock = new ShiftedClock();
        await using var management = await ManagementIdentityHost.StartAsync(services: s => s.AddSingleton<TimeProvider>(clock));
        var host = management.Host;
        foreach (var id in new[] { "used", "expired", "replaced", "other", "stranger" })
            await PrivilegedAsync(management, id);

        var code = await IssueAsync(management, "used");
        var browser = await SignedInWithPasswordAsync(host, "used");
        Value(await browser.BeginAsync(code));
        Refusal(await browser.BeginAsync(code)).Should().Be(Refused);

        var old = await IssueAsync(management, "replaced");
        var newer = await IssueAsync(management, "replaced");
        var replaced = await SignedInWithPasswordAsync(host, "replaced");
        Refusal(await replaced.BeginAsync(old)).Should().Be(Refused);
        host.User("replaced")!.AccessFailedCount.Should().Be(1, "a refused code counts towards the lockout");
        Value(await replaced.BeginAsync(newer));

        var others = await IssueAsync(management, "other");
        Refusal(await (await SignedInWithPasswordAsync(host, "stranger")).BeginAsync(others)).Should().Be(Refused);
        // Without the password there is no enrollment cookie.
        Refusal(await new Browser(host).BeginAsync(others)).Should().Be("NotSignedIn");

        var stale = await IssueAsync(management, "expired");
        clock.Advance(TimeSpan.FromMinutes(61));
        Refusal(await (await SignedInWithPasswordAsync(host, "expired")).BeginAsync(stale)).Should().Be(Refused);
        host.User("expired")!.TwoFactorEnabled.Should().BeFalse();
    }

    [Fact]
    public async Task H11_ACodeEndsOnAPasswordOrMfaReset()
    {
        await using var management = await ManagementIdentityHost.StartAsync();
        var host = management.Host;
        await PrivilegedAsync(management, "alice");
        await PrivilegedAsync(management, "bob");

        var beforeMfaReset = await IssueAsync(management, "alice");
        await management.Ok(new ResetAccountMfa("alice"));
        Refusal(await (await SignedInWithPasswordAsync(host, "alice")).BeginAsync(beforeMfaReset)).Should().Be(Refused);

        var beforePasswordReset = await IssueAsync(management, "bob");
        var pending = await SignedInWithPasswordAsync(host, "bob");
        await management.Ok(new ResetAccountPassword("bob"));
        (await pending.BeginAsync(beforePasswordReset)).IsLeft.Should().BeTrue();

        var token = management.Resets.Sent.Single().Token;
        Value(await new Browser(host).SelfAsync(a => a.ResetPasswordAsync("bob", token, NewPassword, default)));
        var after = new Browser(host);
        Value(await after.PasswordAsync("bob", NewPassword)).Should().Be(IamSignInResult.MfaEnrollmentRequired);
        Refusal(await after.BeginAsync(beforePasswordReset)).Should().Be(Refused);
    }

    [SqlServerFact]
    [Trait("Category", "SqlServer")]
    public async Task H11_OfTwoUsesAtOnceExactlyOneSucceeds()
    {
        await using var database = await SqlServerDatabase.CreateAsync();
        var barrier = new CodeUseBarrier();
        await using var management = await ManagementIdentityHost.StartAsync(sqlServer: database.ConnectionString, interceptor: barrier);
        var host = management.Host;
        await PrivilegedAsync(management, "alice");
        var code = await IssueAsync(management, "alice");
        var first = await SignedInWithPasswordAsync(host, "alice");
        var second = new Browser(host);
        second.Cookies[Browser.Enrollment] = first.Cookies[Browser.Enrollment];
        barrier.Arm();

        var results = await Task.WhenAll(first.BeginAsync(code), second.BeginAsync(code));

        barrier.Arrived.Should().Be(2, "both had read the unused code");
        results.Count(r => r.IsRight).Should().Be(1);
        management.Records("mfa.enrollment-started").Should().ContainSingle();
    }

    [Theory]
    [InlineData("more-access")]
    [InlineData("own")]
    [InlineData("mfa-enabled")]
    [InlineData("no-password")]
    [InlineData("deactivated")]
    [InlineData("unknown")]
    public async Task H12_IssuingIsRefusedWithOneFailureRecordAndStoresNothing(string account)
    {
        await using var management = await ManagementIdentityHost.StartAsync();
        var host = management.Host;
        await management.AccountAsync("helpdesk");
        await management.Grant(Helpdesk, Manage);
        if (account is not "unknown" and not "own")
            await management.AccountAsync(account);
        switch (account)
        {
            case "more-access":
                await management.Grant("user:more-access", "iam.access.manage");
                break;
            case "mfa-enabled":
                await host.ChangeUserAsync(account, (users, user) => users.SetTwoFactorEnabledAsync(user, true));
                break;
            case "no-password":
                await host.ChangeUserAsync(account, (users, user) => users.RemovePasswordAsync(user));
                break;
            case "deactivated":
                await management.Ok(new DeactivateAccount(account));
                break;
        }

        var target = account == "own" ? "helpdesk" : account;
        var failures = management.Failures().Count;

        var result = await management.As(Helpdesk, new IssueMfaEnrollmentCode(target, IamEnrollmentCodes.NewCode()));

        result.IsLeft.Should().BeTrue();
        management.Failures().Skip(failures).Should().ContainSingle()
            .Which.Operation.Should().Be("iam.accounts.issue-mfa-enrollment-code");
        StoredCodes(host).Should().BeEmpty();
    }

    [Theory]
    [InlineData("account-gains-access")]
    [InlineData("account-gains-unregistered-permission")]
    [InlineData("issuer-loses-access")]
    [InlineData("issuer-deactivated")]
    public async Task H13_TheIssuersAuthorityIsCheckedAgainWhenTheCodeIsUsed(string change)
    {
        await using var management = await ManagementIdentityHost.StartAsync();
        var host = management.Host;
        await management.AccountAsync("helpdesk");
        await management.Grant(Helpdesk, Read, Manage);
        await PrivilegedAsync(management, "alice");
        var code = await IssueAsync(management, "alice", Helpdesk);

        switch (change)
        {
            case "account-gains-access":
                await management.Grant("user:alice", "iam.access.manage");
                break;
            case "account-gains-unregistered-permission":
                await host.GrantAsync("alice", "invoices.approve");
                break;
            case "issuer-loses-access":
                IdentityHost.Ok(await host.Operation(async services =>
                {
                    var db = services.GetRequiredService<IamDbContext>();
                    db.RemoveRange(db.Set<DirectGrantEntity>().Where(g => g.SubjectId == "helpdesk" && g.PermissionId == Manage));
                    await db.SaveChangesAsync();
                }));
                break;
            default:
                await management.Ok(new DeactivateAccount("helpdesk"));
                break;
        }

        var browser = await SignedInWithPasswordAsync(host, "alice");
        Refusal(await browser.BeginAsync(code)).Should().Be(Refused);

        management.Records("mfa.enrollment-failed").Should().ContainSingle().Which.ReasonCode.Should().Be("issuer-not-authorized");
        host.User("alice")!.AccessFailedCount.Should().Be(1);
    }

    [Fact]
    public async Task H14_AnAuditFaultChangesNothingAndTheUnusedCodeStillWorks()
    {
        await using var management = await ManagementIdentityHost.StartAsync();
        var host = management.Host;
        var manager = await management.ServiceTokenAsync("manager", Read, Manage);
        await PrivilegedAsync(management, "alice");
        var code = await IssueAsync(management, "alice");
        var stored = StoredCodes(host);

        host.Spy.FailAuditInserts();
        var response = await management.SendAsync(HttpMethod.Post, "/iam/accounts/mfa-enrollment-code", manager, new { accountId = "alice" });

        response.IsSuccessStatusCode.Should().BeFalse();
        (await response.Content.ReadAsStringAsync()).Should().NotContain("\"code\"");
        StoredCodes(host).Should().Equal(stored);

        var browser = await SignedInWithPasswordAsync(host, "alice");
        var stamp = host.User("alice")!.SecurityStamp;
        host.Spy.FailAuditInserts();
        (await browser.BeginAsync(code)).IsLeft.Should().BeTrue();

        StoredCodes(host).Should().Equal(stored);
        host.User("alice")!.SecurityStamp.Should().Be(stamp);
        Value(await browser.BeginAsync(code));
        StoredCodes(host).Should().BeEmpty();
    }

    [Fact]
    public async Task H21_ASystemIdentityCannotIssueACode()
    {
        await using var management = await ManagementIdentityHost.StartAsync();
        var host = management.Host;
        await PrivilegedAsync(management, "alice");
        await management.Grant("system:job", Read, Manage);
        Refusal(await (await SignedInWithPasswordAsync(host, "alice")).BeginAsync("made-up")).Should().Be(Refused);
        var failures = management.Failures().Count;

        var result = await management.As("system:job", new IssueMfaEnrollmentCode("alice", IamEnrollmentCodes.NewCode()));

        IdentityHost.Error(result).Should().BeOfType<ValidationException>()
            .Which.Message.Should().Contain("IIamMfaEnrollmentAuthorization.CreateCodeAsync");
        management.Failures().Skip(failures).Should().ContainSingle()
            .Which.Operation.Should().Be("iam.accounts.issue-mfa-enrollment-code");
        StoredCodes(host).Should().BeEmpty();
        host.User("alice")!.AccessFailedCount.Should().Be(1);
    }

    [Fact]
    public async Task H22_AnMfaResetKeepsTheFailureCountAndTheLockout()
    {
        await using var management = await ManagementIdentityHost.StartAsync();
        var host = management.Host;
        await management.AccountAsync("failing");
        await management.AccountAsync("locked");
        for (var i = 0; i < 2; i++)
            await host.ChangeUserAsync("failing", (users, user) => users.AccessFailedAsync(user));
        for (var i = 0; i < 6; i++) // the fifth locks the account and restarts the count
            await host.ChangeUserAsync("locked", (users, user) => users.AccessFailedAsync(user));
        var (failing, locked) = (host.User("failing")!, host.User("locked")!);
        (failing.AccessFailedCount, failing.LockoutEnd).Should().Be((2, null));
        locked.AccessFailedCount.Should().Be(1);
        locked.LockoutEnd.Should().BeAfter(DateTimeOffset.UtcNow);

        foreach (var before in new[] { failing, locked })
        {
            await management.Ok(new ResetAccountMfa(before.Id));

            var after = host.User(before.Id)!;
            after.SecurityStamp.Should().NotBe(before.SecurityStamp, "the reset ran");
            after.AccessFailedCount.Should().Be(before.AccessFailedCount);
            after.LockoutEnd.Should().Be(before.LockoutEnd);
        }
    }

    /// <summary>An account with a password that needs MFA.</summary>
    private static async Task PrivilegedAsync(ManagementIdentityHost management, string id)
    {
        await management.AccountAsync(id);
        await management.Grant("user:" + id, Read);
    }

    private static async Task<string> IssueAsync(ManagementIdentityHost management, string accountId, string issuer = Root)
    {
        var code = IamEnrollmentCodes.NewCode();
        await management.Ok(new IssueMfaEnrollmentCode(accountId, code), issuer);
        return code;
    }

    private static async Task<Browser> SignedInWithPasswordAsync(IdentityHost host, string user)
    {
        var browser = new Browser(host);
        Value(await browser.PasswordAsync(user)).Should().Be(IamSignInResult.MfaEnrollmentRequired);
        return browser;
    }

    private static List<string?> StoredCodes(IdentityHost host)
        => host.Read(db => db.Set<IdentityUserToken<string>>().AsNoTracking()
            .Where(t => t.Name == "MfaEnrollmentCode").Select(t => t.Value).ToList());

    /// <summary>Every value of every table of the SQLite database.</summary>
    private static string AllStoredText(IdentityHost host)
    {
        using var connection = new SqliteConnection(host.ConnectionString);
        connection.Open();
        var tables = new List<string>();
        using (var command = connection.CreateCommand())
        {
            command.CommandText = "SELECT name FROM sqlite_master WHERE type = 'table'";
            using var reader = command.ExecuteReader();
            while (reader.Read())
                tables.Add(reader.GetString(0));
        }

        var text = new StringBuilder();
        foreach (var table in tables)
        {
            using var command = connection.CreateCommand();
            command.CommandText = $"SELECT * FROM \"{table}\"";
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                for (var column = 0; column < reader.FieldCount; column++)
                    text.Append(Convert.ToString(reader.GetValue(column), CultureInfo.InvariantCulture)).Append('\n');
            }
        }

        return text.ToString();
    }

    /// <summary>Holds the first two saves that consume a code until both arrived, so that both have read it unused.</summary>
    private sealed class CodeUseBarrier : SaveChangesInterceptor
    {
        private readonly TaskCompletionSource _both = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _arrived;
        private volatile bool _armed;

        public int Arrived => Volatile.Read(ref _arrived);

        public void Arm() => _armed = true;

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (_armed && eventData.Context!.ChangeTracker.Entries<IdentityUserToken<string>>()
                    .Any(e => e.State == EntityState.Deleted && e.Entity.Name == "MfaEnrollmentCode"))
            {
                if (Interlocked.Increment(ref _arrived) == 2)
                    _both.SetResult();
                await _both.Task.WaitAsync(TimeSpan.FromSeconds(30), cancellationToken);
            }

            return result;
        }
    }
}
