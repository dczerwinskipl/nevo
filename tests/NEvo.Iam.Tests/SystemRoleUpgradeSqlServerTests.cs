using System.Text.Json;
using NEvo.Iam.Management;
using static NEvo.Iam.Tests.ManagementHost;
using static NEvo.Iam.Tests.RoleConcurrencyScenario;
using static NEvo.Iam.Tests.UpgradeScenario;

namespace NEvo.Iam.Tests;

/// <summary>
/// The approved system-role upgrade with genuinely concurrent transactions on SQL Server (architecture §7e, U5, U6 and the
/// dismissal race of U7). Barriers and signals order the operations, never delays.
/// </summary>
[Trait("Category", "SqlServer")]
public sealed class SystemRoleUpgradeSqlServerTests
{
    [SqlServerTheory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task U5_HostsStartingTogetherWithTheApproval_ApplyItOnce(int hosts, bool readCommittedSnapshot)
    {
        await using var database = await SqlServerDatabase.CreateAsync(readCommittedSnapshot);
        var version = await VersionOf(1);
        await InstallAndPropose(database);
        var barriers = new SaveBarriers().HoldUpdates<RoleEntity>(hosts);
        var started = Enumerable.Range(0, hosts)
            .Select(_ => Create(1, version, sqlServer: database.ConnectionString, interceptor: barriers)).ToList();
        try
        {
            var results = await Task.WhenAll(started.Select(h => Task.Run(() => TryStart(h))));

            results.Should().OnlyContain(e => e == null, string.Join(Environment.NewLine, results.Where(e => e != null)));
            var first = started[0];
            first.Upgrades().Should().ContainSingle();
            first.Proposal(version).Status.Should().Be(ProposalStatus.Applied);
            first.PermissionsOf(Role).Should().Contain("iam.test.users.manage").And.OnlyHaveUniqueItems();
            var lost = first.LostUpgrades();
            lost.Should().HaveCount(started.Sum(h => h.Repeats())).And.OnlyContain(a => a.ReasonCode == "concurrency-conflict");
            lost.Count.Should().BeGreaterThanOrEqualTo(hosts - 1);
        }
        finally
        {
            foreach (var host in started)
                await host.DisposeAsync();
        }
    }

    [SqlServerTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task U6_AnUpgradeHeldWhileAnAssignmentCommits_RepeatsAndApplies(bool readCommittedSnapshot)
    {
        await using var database = await SqlServerDatabase.CreateAsync(readCommittedSnapshot);
        var version = await VersionOf(1);
        await InstallAndPropose(database);
        await using var old = Create(0, sqlServer: database.ConnectionString);
        var hold = new HoldAtAdvance();
        await using var upgrading = Create(1, version, sqlServer: database.ConnectionString, interceptor: hold);

        var (started, assigned) = await hold.Interleave(
            () => TryStart(upgrading),
            () => old.As(Root, new AssignRole(User("z"), Role, ScopeDto.None, null)));

        ShouldSucceed(assigned);
        started.Should().BeNull();
        upgrading.Repeats().Should().Be(1);
        upgrading.LostUpgrades().Should().ContainSingle().Which.ReasonCode.Should().Be("concurrency-conflict");
        upgrading.Upgrades().Should().ContainSingle();
        (await upgrading.GrantsOf<ManageUsers>(Z)).Should().NotBeEmpty();
    }

    [SqlServerTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task U6_AnAssignmentHeldWhileTheUpgradeCommits_Conflicts(bool readCommittedSnapshot)
    {
        await using var database = await SqlServerDatabase.CreateAsync(readCommittedSnapshot);
        var version = await VersionOf(1);
        await InstallAndPropose(database);
        var hold = new HoldAtAdvance();
        await using var old = Create(0, sqlServer: database.ConnectionString, interceptor: hold);
        await using var upgrading = Create(1, version, sqlServer: database.ConnectionString);

        var (assigned, started) = await hold.Interleave(
            () => old.As(Root, new AssignRole(User("z"), Role, ScopeDto.None, null)),
            () => TryStart(upgrading));

        started.Should().BeNull();
        ShouldConflict(assigned, Role);
        upgrading.Assignments(Z).Should().BeEmpty();
        upgrading.Upgrades().Should().ContainSingle();
    }

    [SqlServerTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task U7_AnUpgradeHeldWhileADismissalCommits_RepeatsAndApplies(bool readCommittedSnapshot)
    {
        await using var database = await SqlServerDatabase.CreateAsync(readCommittedSnapshot);
        var version = await VersionOf(1);
        var proposal = await InstallAndPropose(database);
        await using var administrator = Create(1, sqlServer: database.ConnectionString);
        var hold = new HoldAtAdvance();
        await using var upgrading = Create(1, version, sqlServer: database.ConnectionString, interceptor: hold);

        var (started, dismissed) = await hold.Interleave(
            () => TryStart(upgrading),
            () => administrator.As(Root, new DismissRoleTemplateProposal(proposal)));

        ShouldSucceed(dismissed);
        started.Should().BeNull();
        upgrading.Repeats().Should().Be(1);
        upgrading.Proposal(version).Status.Should().Be(ProposalStatus.Applied);
        upgrading.PermissionsOf(Role).Should().Contain("iam.test.users.manage");
        var details = JsonSerializer.Deserialize<Dictionary<string, string>>(upgrading.Upgrades().Should().ContainSingle().Which.Details!)!;
        details.Should().Contain("previousStatus", "Dismissed");
    }

    [SqlServerTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task U7_ADismissalHeldWhileTheUpgradeCommits_Conflicts(bool readCommittedSnapshot)
    {
        await using var database = await SqlServerDatabase.CreateAsync(readCommittedSnapshot);
        var version = await VersionOf(1);
        var proposal = await InstallAndPropose(database);
        var hold = new HoldAtAdvance(context => context!.ChangeTracker.Entries<RoleTemplateProposal>().Any(e => e.State == EntityState.Modified));
        await using var administrator = Create(1, sqlServer: database.ConnectionString, interceptor: hold);
        await using var upgrading = Create(1, version, sqlServer: database.ConnectionString);

        var (dismissed, started) = await hold.Interleave(
            () => administrator.As(Root, new DismissRoleTemplateProposal(proposal)),
            () => TryStart(upgrading));

        started.Should().BeNull();
        ShouldConflict(dismissed, Role);
        upgrading.Proposal(version).Status.Should().Be(ProposalStatus.Applied);
        upgrading.Successes().Should().NotContain(a => a.Action == DismissRoleTemplateProposalHandler.Action);
    }

    /// <summary>The old installation, then a start of the new definition without approval; returns the pending proposal's id.</summary>
    private static async Task<string> InstallAndPropose(SqlServerDatabase database)
    {
        await using (var old = Create(0, sqlServer: database.ConnectionString))
            await Install(old);
        await using var pending = Create(1, sqlServer: database.ConnectionString);
        (await TryStart(pending)).Should().BeNull();
        return pending.Proposal(await VersionOf(1)).Id.ToString("D");
    }
}
