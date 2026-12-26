using Microsoft.Data.Sqlite;
using NEvo.Audit;
using NEvo.Audit.EntityFramework;
using NEvo.Iam.Management;

namespace NEvo.Iam.Tests;

/// <summary>Failure paths of the startup synchronization (architecture §7e, S3 c/d and S4) on SQLite, where a fault can be injected.</summary>
public sealed class StartupSyncTests
{
    private static readonly string[] SyncOperations = [IamCatalogSync.CatalogOperation, IamCatalogSync.TemplatesOperation];

    [Fact]
    public async Task S3c_AFailedInsertWhoseOwnRowDoesNotExist_IsNoConflict_AndFailsTheStartAtOnce()
    {
        var faults = new FailCommands();
        await using var host = StartupHost.Create(StartupVersion.V1, bootstrap: false, interceptors: faults);
        faults.Arm(text => text.Contains("INSERT INTO \"CatalogPermissions\"", StringComparison.Ordinal), () => new InvalidOperationException("Injected insert fault."));

        var error = await host.TryStartAsync();

        error.Should().BeOfType<InvalidOperationException>().Which.Message.Should().Contain(IamCatalogSync.CatalogOperation);
        error!.InnerException.Should().BeAssignableTo<DbUpdateException>().Which.InnerException!.Message.Should().Be("Injected insert fault.");
        host.Repeats.Should().Be(0);
        Lost(host).Should().ContainSingle().Which.ReasonCode.Should().Be("database-error");
        host.Rows<CatalogPermission>().Should().BeEmpty();
        Successes(host).Should().BeEmpty();
    }

    [Fact]
    public async Task S3d_AFailedSaveOfANewRolesPermissionRows_IsNoConflict_AndRollsTheRoleBack()
    {
        var faults = new FailCommands();
        await using var host = StartupHost.Create(StartupVersion.V1, bootstrap: false, interceptors: faults);
        faults.Arm(text => text.Contains("INSERT INTO \"IamRolePermissions\"", StringComparison.Ordinal), () => new InvalidOperationException("Injected permission rows fault."));

        var error = await host.TryStartAsync();

        error.Should().BeOfType<InvalidOperationException>().Which.Message.Should().Contain(IamCatalogSync.TemplatesOperation);
        error!.InnerException.Should().BeAssignableTo<DbUpdateException>().Which.InnerException!.Message.Should().Be("Injected permission rows fault.");
        host.Repeats.Should().Be(0);
        Lost(host).Should().ContainSingle().Which.Should().Match<AuditRecord>(a => a.Operation == IamCatalogSync.TemplatesOperation && a.ReasonCode == "database-error");
        host.Rows<RoleEntity>().Should().BeEmpty("the role insert rolled back with its permission rows");
        host.Rows<CatalogPermission>().Should().NotBeEmpty("the catalog step had committed");
    }

    [Fact]
    public async Task S4_AConflictInjectedIntoEveryAttempt_RunsFiveAttempts_AndFailsWithTheLastDatabaseError()
    {
        var path = Path.Combine(Path.GetTempPath(), $"nevo-iam-{Guid.NewGuid():N}.db");
        try
        {
            var conflict = new AlwaysConflictCatalogUpdates();
            await using (var old = StartupHost.Create(StartupVersion.V1, path: path, bootstrap: false))
                await old.StartAsync();
            await using var host = StartupHost.Create(StartupVersion.Renamed, path: path, bootstrap: false, interceptors: conflict);
            var before = host.Rows<CatalogPermission>();
            var rolesBefore = host.Rows<RoleEntity>();
            var recordsBefore = host.Host.Audits().Count;
            conflict.Armed = true;

            var error = await host.TryStartAsync();

            error.Should().BeOfType<InvalidOperationException>().Which.Message.Should().Contain(IamCatalogSync.CatalogOperation);
            error!.InnerException.Should().BeOfType<DbUpdateConcurrencyException>("the database error of the last attempt, never the internal carrier");
            host.Repeats.Should().Be(IamCatalogSync.MaxAttempts - 1);
            var lost = Lost(host);
            lost.Should().HaveCount(IamCatalogSync.MaxAttempts).And.OnlyContain(a => a.ReasonCode == "concurrency-conflict");
            host.Rows<CatalogPermission>().Should().BeEquivalentTo(before, "nothing partial remains");
            host.Rows<RoleEntity>().Should().BeEquivalentTo(rolesBefore);
            host.Host.Audits().Count.Should().Be(recordsBefore + IamCatalogSync.MaxAttempts, "only the Failed records");
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            try { File.Delete(path); } catch (IOException) { }
        }
    }

    [Theory]
    [InlineData("CatalogPermissions")]
    [InlineData("IamRoles")]
    public async Task ATransientFaultInAnInsert_IsRetriedByTheCoordinator_WithoutASynchronizationRepeat(string table)
    {
        var faults = new FailCommands();
        await using var host = StartupHost.Create(
            StartupVersion.V1, bootstrap: false, messaging: o => o.DefaultRetryMode = NEvo.Transactions.TransactionRetryMode.Enabled, interceptors: faults);
        faults.Arm(text => text.Contains($"INSERT INTO \"{table}\"", StringComparison.Ordinal), () => new TimeoutException("Injected transient fault."));

        var error = await host.TryStartAsync();

        error.Should().BeNull("the coordinator retries a transient failure; the carrier must not hide it");
        host.Repeats.Should().Be(0);
        host.Rows<CatalogPermission>().Should().NotBeEmpty();
        host.Rows<RoleEntity>().Should().NotBeEmpty();
    }

    private static List<AuditRecord> Successes(StartupHost host)
        => host.Host.Audits().Where(a => a.Source == AuditRecordSource.Operation).ToList();

    private static List<AuditRecord> Lost(StartupHost host)
        => host.Host.Audits().Where(a => a.Source == AuditRecordSource.FinalOutcome && SyncOperations.Contains(a.Operation)).ToList();
}
