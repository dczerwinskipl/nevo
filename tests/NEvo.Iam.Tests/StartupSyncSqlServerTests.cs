using NEvo.Audit;
using NEvo.Audit.EntityFramework;
using NEvo.Iam.Management;

namespace NEvo.Iam.Tests;

/// <summary>
/// Hosts that start together (architecture §7e, S1–S3) on a real SQL Server: each host has its own scope, context and transaction
/// per attempt, and a barrier per kind of save holds every host until all have read the old state. No delay is involved.
/// </summary>
[Trait("Category", "SqlServer")]
public sealed class StartupSyncSqlServerTests
{
    private static readonly string[] SyncOperations = [IamCatalogSync.CatalogOperation, IamCatalogSync.TemplatesOperation];

    [SqlServerTheory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task S1_SeveralHostsStartingTogetherOnAFreshDatabase_AllStart(int hosts, bool readCommittedSnapshot)
    {
        await using var database = await SqlServerDatabase.CreateAsync(readCommittedSnapshot);
        var barriers = new SaveBarriers().HoldInserts<CatalogPermission>(hosts).HoldInserts<RoleEntity>(hosts);
        var started = Enumerable.Range(0, hosts)
            .Select(_ => StartupHost.Create(StartupVersion.V1, sqlServer: database.ConnectionString, interceptors: barriers)).ToList();
        try
        {
            var results = await Task.WhenAll(started.Select(h => Task.Run(h.TryStartAsync)));

            results.Should().OnlyContain(e => e == null, string.Join(Environment.NewLine, results.Where(e => e != null)));
            var first = started[0];
            var successes = Successes(first);
            var catalog = first.Rows<CatalogPermission>();
            catalog.Should().HaveCount(9, "the six management permissions, invoices.read, invoices.archive, invoices.export and nothing twice");
            successes.Where(a => a.Action == "iam.catalog.permission-added").Select(a => a.Target).Should().BeEquivalentTo(catalog.Select(c => c.PermissionId), "one success record per row");
            successes.Where(a => a.Action == "iam.role.created-from-template").Select(a => a.Target).Should().BeEquivalentTo("iam-administrator", "accountant");
            first.Rows<RoleEntity>().Should().HaveCount(2);
            first.Rows<BootstrapRunEntity>().Should().ContainSingle("one bootstrap run");
            successes.Where(a => a.Action == IamBootstrap.RoleAssignedAction).Should().ContainSingle();
            AssertLostAttempts(started, "database-error", expectedAtLeast: hosts - 1);
        }
        finally
        {
            foreach (var host in started)
                await host.DisposeAsync();
        }
    }

    [SqlServerTheory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task S2_SeveralHostsStartingTogetherOnAnExistingDatabase_ApplyTheNewVersionOnce(int hosts, bool readCommittedSnapshot)
    {
        await using var database = await SqlServerDatabase.CreateAsync(readCommittedSnapshot);
        await using (var old = StartupHost.Create(StartupVersion.V1, sqlServer: database.ConnectionString, bootstrap: false))
            await old.StartAsync();
        var barriers = new SaveBarriers().HoldInserts<CatalogPermission>(hosts).HoldInserts<RoleTemplateProposal>(hosts);
        var started = Enumerable.Range(0, hosts)
            .Select(_ => StartupHost.Create(StartupVersion.V2, sqlServer: database.ConnectionString, bootstrap: false, interceptors: barriers)).ToList();
        try
        {
            var results = await Task.WhenAll(started.Select(h => Task.Run(h.TryStartAsync)));

            results.Should().OnlyContain(e => e == null, string.Join(Environment.NewLine, results.Where(e => e != null)));
            var first = started[0];
            var successes = Successes(first);
            successes.Where(a => a.Action == "iam.catalog.permission-added" && a.Target == "reports.view").Should().ContainSingle("the same new permission");
            successes.Where(a => a.Action == "iam.catalog.permission-updated" && a.Target == "invoices.export").Should().ContainSingle("the same changed descriptor");
            successes.Where(a => a.Action == "iam.role-template.proposal-created" && a.Target == "accountant").Should().ContainSingle("the same changed template");
            first.Rows<RoleTemplateProposal>().Should().ContainSingle();
            first.Rows<CatalogPermission>().Should().ContainSingle(c => c.PermissionId == "reports.view")
                .And.ContainSingle(c => c.PermissionId == "invoices.export" && c.DisplayName == "Export invoices (v2)");
            AssertLostAttempts(started, "database-error", expectedAtLeast: hosts - 1);
        }
        finally
        {
            foreach (var host in started)
                await host.DisposeAsync();
        }
    }

    [SqlServerTheory]
    [InlineData(2, false)]
    [InlineData(4, true)]
    public async Task S2_TheSameChangedDescriptorOnManyHosts_ConflictsOnTheUpdateAndIsAppliedOnce(int hosts, bool readCommittedSnapshot)
    {
        await using var database = await SqlServerDatabase.CreateAsync(readCommittedSnapshot);
        await using (var old = StartupHost.Create(StartupVersion.V1, sqlServer: database.ConnectionString, bootstrap: false))
            await old.StartAsync();
        var barriers = new SaveBarriers().HoldUpdates<CatalogPermission>(hosts);
        var started = Enumerable.Range(0, hosts)
            .Select(_ => StartupHost.Create(StartupVersion.Renamed, sqlServer: database.ConnectionString, bootstrap: false, interceptors: barriers)).ToList();
        try
        {
            var results = await Task.WhenAll(started.Select(h => Task.Run(h.TryStartAsync)));

            results.Should().OnlyContain(e => e == null, string.Join(Environment.NewLine, results.Where(e => e != null)));
            Successes(started[0]).Where(a => a.Action == "iam.catalog.permission-updated").Should().ContainSingle("the update is recorded by the host that made it");
            AssertLostAttempts(started, "concurrency-conflict", expectedAtLeast: hosts - 1);
        }
        finally
        {
            foreach (var host in started)
                await host.DisposeAsync();
        }
    }

    [SqlServerFact]
    public async Task S3a_AnotherHostCommitsAPlannedKey_ButTheFailedRowDoesNotExist_NoRepeat()
    {
        await using var database = await SqlServerDatabase.CreateAsync();
        var rollback = new AfterRollback();
        await using var host = StartupHost.Create(
            StartupVersion.V1, sqlServer: database.ConnectionString, bootstrap: false,
            permissions: a => a.AddPermission<StartupFirst>().AddPermission<StartupTooLong>(), interceptors: rollback);
        rollback.Arm(() => StartupHost.CommitCatalogRowAsync(database.ConnectionString, "tests", StartupFirst.Descriptor));

        var error = await host.TryStartAsync();

        error.Should().BeOfType<InvalidOperationException>().Which.Message.Should().Contain(IamCatalogSync.CatalogOperation);
        error!.InnerException.Should().BeAssignableTo<DbUpdateException>("the database error of the failed row, never the internal carrier");
        host.Repeats.Should().Be(0);
        Lost(host).Should().ContainSingle().Which.ReasonCode.Should().Be("database-error");
        host.Rows<CatalogPermission>().Select(c => c.PermissionId).Should().Equal("aa.first");
        Successes(host).Should().BeEmpty();
    }

    [SqlServerFact]
    public async Task S3b_TheAuditSaveFails_AndAnotherHostCommitsAPlannedKey_NoRepeat()
    {
        await using var database = await SqlServerDatabase.CreateAsync();
        var rollback = new AfterRollback();
        var faults = new FailCommands();
        await using var host = StartupHost.Create(
            StartupVersion.V1, sqlServer: database.ConnectionString, bootstrap: false,
            permissions: a => a.AddPermission<StartupFirst>(), interceptors: [rollback, faults]);
        faults.Arm(
            text => text.Contains("audit_records", StringComparison.Ordinal) && (text.Contains("INSERT", StringComparison.Ordinal) || text.Contains("MERGE", StringComparison.Ordinal)),
            () => new InvalidOperationException("Injected audit fault."));
        rollback.Arm(() => StartupHost.CommitCatalogRowAsync(database.ConnectionString, "tests", StartupFirst.Descriptor));

        var error = await host.TryStartAsync();

        error.Should().BeOfType<InvalidOperationException>().Which.ToString().Should().Contain("Injected audit fault.");
        host.Repeats.Should().Be(0);
        Lost(host).Should().ContainSingle().Which.ReasonCode.Should().Be("audit-write-failed");
        host.Rows<CatalogPermission>().Select(c => c.PermissionId).Should().Equal("aa.first");
    }

    [SqlServerFact]
    public async Task S3e_Control_AnotherHostCommitsTheFailedRowItself_OneRepeatAndTheHostStarts()
    {
        await using var database = await SqlServerDatabase.CreateAsync();
        var rollback = new AfterRollback();
        await using var host = StartupHost.Create(
            StartupVersion.V1, sqlServer: database.ConnectionString, bootstrap: false,
            permissions: a => a.AddPermission<StartupFirst>().AddPermission<StartupTooLong>(), interceptors: rollback);
        rollback.Arm(() => StartupHost.CommitCatalogRowAsync(database.ConnectionString, "tests", StartupTooLong.Descriptor));

        var error = await host.TryStartAsync();

        error.Should().BeNull();
        host.Repeats.Should().Be(1);
        Lost(host).Should().ContainSingle().Which.ReasonCode.Should().Be("database-error");
        host.Rows<CatalogPermission>().Select(c => c.PermissionId).Should().Contain(["aa.first", "zz.too-long"]);
        var successes = Successes(host);
        successes.Should().ContainSingle(a => a.Action == "iam.catalog.permission-added" && a.Target == "aa.first");
        successes.Should().NotContain(a => a.Target == "zz.too-long", "that row was committed by the other host");
    }

    private static List<AuditRecord> Successes(StartupHost host)
        => host.Host.Audits().Where(a => a.Source == AuditRecordSource.Operation).ToList();

    private static List<AuditRecord> Lost(StartupHost host)
        => host.Host.Audits().Where(a => a.Source == AuditRecordSource.FinalOutcome && SyncOperations.Contains(a.Operation)).ToList();

    /// <summary>Each lost attempt, and only a lost attempt, leaves one Failed record of its operation.</summary>
    private static void AssertLostAttempts(List<StartupHost> hosts, string reason, int expectedAtLeast)
    {
        var lost = Lost(hosts[0]);
        lost.Should().HaveCount(hosts.Sum(h => h.Repeats), "one Failed record per lost attempt, none for a host that did not repeat");
        lost.Count.Should().BeGreaterThanOrEqualTo(expectedAtLeast);
        lost.Should().OnlyContain(a => a.Outcome == AuditOutcome.Failed && a.ReasonCode == reason);
    }
}
