using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;
using NEvo.Audit;
using NEvo.Audit.EntityFramework;
using NEvo.Iam.Management;
using static NEvo.Iam.Tests.ManagementHost;
using static NEvo.Iam.Tests.RoleConcurrencyScenario;
using static NEvo.Iam.Tests.UpgradeScenario;

namespace NEvo.Iam.Tests;

/// <summary>The host-approved upgrade of the system role (architecture §7e, U1–U4, U7, U8) on SQLite.</summary>
public sealed class SystemRoleUpgradeTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"nevo-iam-{Guid.NewGuid():N}.db");

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { File.Delete(_path); } catch (IOException) { }
    }

    [Fact]
    public async Task U1_APendingUpgradeWithoutAMatchingApproval_ChangesNothing_AndWarnsOnEveryStart()
    {
        var before = await Install();
        var version = await VersionOf(1);

        foreach (var approval in new[] { null, new string('0', 64), null })
        {
            await using var host = Create(1, approval, _path);

            (await TryStart(host)).Should().BeNull();

            var warning = host.Warnings().Should().ContainSingle().Which;
            warning.Should().Contain(version).And.Contain("iam.test.users.manage").And.Contain(Setting);
            warning.Contains("does not match", StringComparison.Ordinal).Should().Be(approval is not null);
            host.SystemRole().Should().BeEquivalentTo(before);
            host.PermissionsOf(Role).Should().NotContain("iam.test.users.manage");
            host.Proposal(version).Status.Should().Be(ProposalStatus.Pending);
            host.Upgrades().Should().BeEmpty();
            host.LostUpgrades().Should().BeEmpty();
        }
    }

    [Fact]
    public async Task AValueThatMatchesNothing_WithoutAPendingUpgrade_IsOnlyNoted()
    {
        await using var host = Create(0, new string('0', 64), _path);

        (await TryStart(host)).Should().BeNull();

        host.Logs.Entries.Should().ContainSingle(e => e.Level == LogLevel.Information && e.Message.Contains("matches no pending upgrade", StringComparison.Ordinal));
        host.Warnings().Should().BeEmpty();
        host.Upgrades().Should().BeEmpty();
    }

    [Fact]
    public async Task U2_TheMatchingApproval_GivesEveryHolderTheNewPermissions_Once()
    {
        var before = await Install();
        var version = await VersionOf(1);
        List<RoleAssignmentEntity> assignments;

        await using (var host = Create(1, version, _path))
        {
            assignments = host.Rows<RoleAssignmentEntity>();

            (await TryStart(host)).Should().BeNull();

            foreach (var holder in new[] { Root, Alice })
                (await host.GrantsOf<ManageUsers>(holder)).Should().NotBeEmpty(holder);
            (await host.GrantsOf<ManageUsers>(Bob)).Should().BeEmpty("a revoked administrator stays revoked");
            host.Rows<RoleAssignmentEntity>().Should().BeEquivalentTo(assignments);
            var role = host.SystemRole();
            role.TemplateHash.Should().Be(version);
            role.Revision.Should().Be(before.Revision + 1);
            var proposal = host.Proposal(version);
            proposal.Status.Should().Be(ProposalStatus.Applied);
            proposal.ResolvedAt.Should().NotBeNull();
            var record = host.Upgrades().Should().ContainSingle().Which;
            record.Should().Match<AuditRecord>(a => a.Operation == IamSystemRoleUpgrade.Operation && a.Target == Role
                && a.ActorKind!.ToLower() == "system" && a.ActorId == "iam-system-role-upgrade");
            var details = JsonSerializer.Deserialize<Dictionary<string, string>>(record.Details!)!;
            details.Should().Contain("proposal", proposal.Id.ToString("D")).And.Contain("version", version)
                .And.Contain("previousVersion", before.TemplateHash!).And.Contain("previousStatus", "Pending")
                .And.Contain("approval", Setting).And.Contain("approvedVersion", version)
                .And.Contain("added", "iam.test.users.manage").And.Contain("removed", string.Empty);
        }

        await using var restarted = Create(1, version, _path);
        var audits = restarted.Audits().Count;
        var upgraded = restarted.SystemRole();

        (await TryStart(restarted)).Should().BeNull();

        restarted.Audits().Should().HaveCount(audits);
        restarted.SystemRole().Should().BeEquivalentTo(upgraded);
        restarted.Warnings().Should().BeEmpty();
    }

    [Fact]
    public async Task U3_AFurtherDefinitionWithTheOldApproval_IsOnlyProposed()
    {
        await Install();
        var version = await VersionOf(1);
        await using (var upgrading = Create(1, version, _path))
            (await TryStart(upgrading)).Should().BeNull();
        await using var host = Create(2, version, _path);
        var before = host.SystemRole();

        (await TryStart(host)).Should().BeNull();

        host.SystemRole().Should().BeEquivalentTo(before);
        host.PermissionsOf(Role).Should().NotContain("iam.test.sessions.manage");
        var later = host.Version();
        host.Proposal(later).Status.Should().Be(ProposalStatus.Pending);
        host.Warnings().Should().ContainSingle().Which.Should().Contain(later).And.Contain("does not match");
        host.Upgrades().Should().ContainSingle("only the earlier upgrade");
    }

    [Theory]
    [InlineData("state", "database-error")]
    [InlineData("audit", "audit-write-failed")]
    public async Task U4_AFaultAfterTheRevisionAdvance_LeavesNothingChanged_AndTheNextStartApplies(string fault, string reason)
    {
        await Install();
        var version = await VersionOf(1);
        await using (var pending = Create(1, path: _path))
            (await TryStart(pending)).Should().BeNull();
        var faults = new FailCommands();

        await using (var host = Create(1, version, _path, interceptor: faults))
        {
            var role = host.SystemRole();
            var permissions = host.PermissionsOf(Role);
            if (fault == "state")
                faults.Arm(text => text.Contains("UPDATE \"RoleTemplateProposals\"", StringComparison.Ordinal), () => new InvalidOperationException("Injected state fault."));
            else
                host.Host.Faults.FailAuditInserts();

            (await TryStart(host)).Should().NotBeNull().And.Subject.As<Exception>().Message.Should().Contain(IamSystemRoleUpgrade.Operation);

            host.Repeats().Should().Be(0);
            host.SystemRole().Should().BeEquivalentTo(role);
            host.PermissionsOf(Role).Should().Equal(permissions);
            host.Proposal(version).Status.Should().Be(ProposalStatus.Pending);
            host.Upgrades().Should().BeEmpty();
            host.LostUpgrades().Should().ContainSingle().Which.ReasonCode.Should().Be(reason);
        }

        await using var next = Create(1, version, _path);
        (await TryStart(next)).Should().BeNull();
        next.PermissionsOf(Role).Should().Contain("iam.test.users.manage");
        next.Upgrades().Should().ContainSingle();
    }

    [Fact]
    public async Task U7_ADismissedProposal_IsAppliedByTheApproval_AndTheDismissalRecordIsUnchanged()
    {
        await Install();
        var version = await VersionOf(1);
        AuditRecord dismissal;
        await using (var pending = Create(1, path: _path))
        {
            (await TryStart(pending)).Should().BeNull();
            ShouldSucceed(await pending.As(Root, new DismissRoleTemplateProposal(pending.Proposal(version).Id.ToString("D"))));
            dismissal = pending.Successes().Single(a => a.Action == DismissRoleTemplateProposalHandler.Action);
        }

        await using var host = Create(1, version, _path);
        (await TryStart(host)).Should().BeNull();

        host.PermissionsOf(Role).Should().Contain("iam.test.users.manage");
        host.Proposal(version).Status.Should().Be(ProposalStatus.Applied);
        var details = JsonSerializer.Deserialize<Dictionary<string, string>>(host.Upgrades().Should().ContainSingle().Which.Details!)!;
        details.Should().Contain("previousStatus", "Dismissed").And.Contain("approvedVersion", version);
        host.Audits().Single(a => a.Id == dismissal.Id).Should().BeEquivalentTo(dismissal);
    }

    /// <summary>SQLite serializes writers, so the concurrent resolution is written on the upgrade's own connection.</summary>
    [Fact]
    public async Task U7_AStatusChangedUnderTheUpgrade_IsAConflict_AndTheRepeatLeavesTheStatusMatchingTheRole()
    {
        await Install();
        var version = await VersionOf(1);
        var change = new ResolveUnderTheSave("Dismissed");
        await using var host = Create(1, version, _path, interceptor: change);
        change.Armed = true;

        (await TryStart(host)).Should().BeNull();

        change.Armed.Should().BeFalse();
        host.Repeats().Should().Be(1);
        host.LostUpgrades().Should().ContainSingle().Which.ReasonCode.Should().Be("concurrency-conflict");
        host.Upgrades().Should().ContainSingle();
        host.Proposal(version).Status.Should().Be(ProposalStatus.Applied);
        host.SystemRole().TemplateHash.Should().Be(version);
    }

    [Fact]
    public async Task AConflictInEveryAttempt_FailsTheStartAfterFiveAttempts_AndChangesNothing()
    {
        await Install();
        var version = await VersionOf(1);
        await using (var pending = Create(1, path: _path))
            (await TryStart(pending)).Should().BeNull();
        var change = new ResolveUnderTheSave("Dismissed") { EveryTime = true };
        await using var host = Create(1, version, _path, interceptor: change);
        var role = host.SystemRole();
        var permissions = host.PermissionsOf(Role);
        var proposal = host.Proposal(version);
        change.Armed = true;

        var failure = await TryStart(host);

        failure.Should().NotBeNull();
        failure!.Message.Should().Be($"IAM operation '{IamSystemRoleUpgrade.Operation}' failed at startup; the host does not start.");
        failure.InnerException.Should().BeOfType<IamConcurrencyConflictException>();
        host.Repeats().Should().Be(IamSystemRoleUpgrade.MaxAttempts - 1);
        host.LostUpgrades().Should().HaveCount(5).And.OnlyContain(a => a.Outcome == AuditOutcome.Failed && a.ReasonCode == "concurrency-conflict");
        host.Upgrades().Should().BeEmpty();
        host.SystemRole().Should().BeEquivalentTo(role);
        host.PermissionsOf(Role).Should().Equal(permissions);
        host.Proposal(version).Should().BeEquivalentTo(proposal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AProposalResolvedUnderACommand_IsAConflict(bool apply)
    {
        await using var seeded = Create(0, path: _path);
        await seeded.StartAsync();
        var id = await seeded.SeedProposal("accountant", "invoices.read");
        var change = new ResolveUnderTheSave(apply ? "Dismissed" : "Applied");
        await using var host = Create(0, path: _path, interceptor: change);
        change.Armed = true;

        var result = await host.As(Root, apply
            ? new ApplyRoleTemplateProposal(id.ToString("D"))
            : new DismissRoleTemplateProposal(id.ToString("D")));

        ShouldConflict(result, "accountant");
        host.Rows<RoleTemplateProposal>().Single(p => p.Id == id).Status.Should().Be(ProposalStatus.Pending);
        host.Conflicts().Should().ContainSingle().Which.Outcome.Should().Be(AuditOutcome.Failed);
    }

    [Fact]
    public async Task U7_ABusinessPermissionAddedToTheStoredProposal_IsNotGranted()
    {
        await Install();
        var version = await VersionOf(1);
        await using (var pending = Create(1, path: _path))
            (await TryStart(pending)).Should().BeNull();
        await using (var connection = new SqliteConnection($"Data Source={_path};Pooling=False"))
        {
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = "UPDATE \"RoleTemplateProposals\" SET \"Permissions\" = '[\"invoices.read\",\"iam.test.users.manage\"]'";
            (await command.ExecuteNonQueryAsync()).Should().Be(1);
        }

        await using var host = Create(1, version, _path);
        (await TryStart(host)).Should().BeNull();

        host.PermissionsOf(Role).Should().Contain("iam.test.users.manage").And.Contain("iam.roles.manage").And.NotContain("invoices.read");
        (await host.GrantsOf<TenantRead>(Alice)).Should().BeEmpty();
    }

    [Fact]
    public async Task U8_AnAdministratorApplyingTheSameProposalByCommand_IsStillDenied()
    {
        await Install();
        var version = await VersionOf(1);
        await using var host = Create(1, path: _path);
        (await TryStart(host)).Should().BeNull();

        var result = await host.As(Root, new ApplyRoleTemplateProposal(host.Proposal(version).Id.ToString("D")));

        ShouldBeDenied(result);
        host.PermissionsOf(Role).Should().NotContain("iam.test.users.manage");
        host.Proposal(version).Status.Should().Be(ProposalStatus.Pending);
    }

    private async Task<RoleEntity> Install()
    {
        await using var old = Create(0, path: _path);
        await UpgradeScenario.Install(old);
        return old.SystemRole();
    }

    /// <summary>Changes the proposal's status inside the transaction of the next save that resolves a proposal.</summary>
    private sealed class ResolveUnderTheSave(string status) : SaveChangesInterceptor
    {
        public bool Armed { get; set; }

        /// <summary>Stays armed, so every attempt loses.</summary>
        public bool EveryTime { get; init; }

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (Armed && eventData.Context!.ChangeTracker.Entries<RoleTemplateProposal>().Any(e => e.State == EntityState.Modified))
            {
                Armed = EveryTime;
                // A plain command: the audit interceptor rejects raw SQL sent through EF.
                await using var command = eventData.Context.Database.GetDbConnection().CreateCommand();
                command.Transaction = eventData.Context.Database.CurrentTransaction!.GetDbTransaction();
                command.CommandText = $"UPDATE \"RoleTemplateProposals\" SET \"Status\" = '{status}'";
                await command.ExecuteNonQueryAsync(cancellationToken);
            }

            return result;
        }
    }
}
