using System.Data.Common;
using LanguageExt;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NEvo.Audit;
using NEvo.Audit.EntityFramework;
using NEvo.Authorization;
using NEvo.Authorization.Extensibility;
using NEvo.Iam.Management;
using static NEvo.Iam.Tests.ManagementHost;

namespace NEvo.Iam.Tests;

/// <summary>Bootstrap grants and delegation (DEC-17), replay, recovery, atomic validation failure and the concurrent race (SQLite file).</summary>
public sealed class BootstrapTests : IAsyncLifetime
{
    private const string Root = "user:root";
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"nevo-iam-boot-{Guid.NewGuid():N}.db");

    public Task InitializeAsync() => Task.CompletedTask;

    public Task DisposeAsync()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { File.Delete(_path); } catch (IOException) { }
        return Task.CompletedTask;
    }

    /// <summary>A host start on the shared database file.</summary>
    private async Task<ManagementHost> Start(string? nonce = null, string[]? grants = null, Action<NevoAuthorizationBuilder>? permissions = null)
    {
        var host = ManagementHost.Create(bootstrapSubject: Root, nonce: nonce, grants: grants, path: _path, permissions: permissions);
        await host.StartAsync();
        return host;
    }

    private static void ShouldSucceed<T>(Either<Exception, T> result)
        => result.IsRight.Should().BeTrue(result.Match(_ => "", e => e.ToString()));

    private static void ShouldBeDenied(Either<Exception, Unit> result)
    {
        result.IsLeft.Should().BeTrue();
        result.IfLeft(e => e.Should().BeAssignableTo<UnauthorizedAccessException>(e.ToString()));
    }

    [Fact]
    public async Task FirstStartAssignsTheAdministratorAndTheConfiguredGrantsAtomically_EachAudited()
    {
        await using var host = await Start(grants: ["invoices.read", "invoices.archive"]);

        var run = host.Rows<BootstrapRunEntity>().Should().ContainSingle().Subject;
        run.Nonce.Should().Be("initial");
        (run.SubjectKind, run.SubjectId).Should().Be(("user", "root"));
        host.Assignments(Root).Should().ContainSingle().Which.Should().Match<RoleAssignmentEntity>(a =>
            a.RoleId == "iam-administrator" && a.Provenance == "bootstrap:initial");
        var grants = host.DirectGrants(Root);
        grants.Should().HaveCount(2).And.OnlyContain(g => g.Provenance == "bootstrap:initial");
        ScopeJson.Deserialize(grants.Single(g => g.PermissionId == "invoices.read").Constraints)["tenant"].Should().BeOfType<ScopeConstraint.Unrestricted>();
        ScopeJson.Deserialize(grants.Single(g => g.PermissionId == "invoices.archive").Constraints).Should().BeEmpty("an unscoped permission is a plain grant");

        var records = host.Successes().Where(r => r.Operation == IamBootstrap.Operation).ToList();
        records.Select(r => r.Action).Should().BeEquivalentTo("iam.bootstrap.role-assigned", "iam.bootstrap.permission-granted", "iam.bootstrap.permission-granted");
        records.Should().OnlyContain(r => r.OperationId == run.AuditEntryId && r.Target == "user:root" && r.ActorKind == "system" && r.ActorId == "iam-bootstrap");
        records.Should().OnlyContain(r => r.Details!.Contains("\"run\":\"initial\"") && r.Details.Contains("\"nonce\":\"initial\""));
        host.Failures().Should().BeEmpty();

        // The bootstrap subject holds exactly that, nothing more (no grant of any other business permission).
        (await host.GrantsOf<TenantRead>(Root)).Should().ContainSingle().Which.Constraints["tenant"].Should().BeOfType<ScopeConstraint.Unrestricted>();
        (await host.GrantsOf<ApproveInvoices>(Root)).Should().BeEmpty();
    }

    [Fact]
    public async Task HostedServices_RunSyncBeforeBootstrap()
    {
        await using var host = ManagementHost.Create(bootstrapSubject: Root, path: _path);
        var hosted = host.Host.Provider.GetServices<Microsoft.Extensions.Hosting.IHostedService>().ToList();
        hosted.IndexOf(host.Host.Provider.GetRequiredService<IamCatalogSync>()).Should().BeLessThan(hosted.IndexOf(host.Bootstrap));
    }

    [Fact]
    public async Task SuccessfulDelegation_TheBootstrapSubjectAssignsAScopedRole_AndTheDelegateSeesOnlyThatScope()
    {
        await using var host = await Start(grants: ["invoices.read"]);

        ShouldSucceed(await host.As(Root, new AssignRole(User("delegate"), "accountant", Tenants("A"), null)));

        var grants = await host.GrantsOf<TenantRead>("user:delegate");
        grants.Should().ContainSingle();
        TenantsOf(grants[0]).Should().BeEquivalentTo(["A"]);
        host.Successes().Should().Contain(r => r.Action == "iam.role.assigned" && r.Target == "user:delegate" && r.ActorId == "root");
    }

    [Fact]
    public async Task GrantNotHeld_IsRefusedForAssignRoleAndGrantPermission_AuditedAndTheStoreUnchanged()
    {
        await using var host = await Start(grants: ["invoices.read"]);
        var assignments = host.Rows<RoleAssignmentEntity>().Count;
        var grants = host.Rows<DirectGrantEntity>().Count;

        ShouldBeDenied(await host.As(Root, new AssignRole(User("x"), "archivist", ScopeDto.None, null)));
        ShouldBeDenied(await host.As(Root, new GrantPermission(User("x"), "invoices.archive", ScopeDto.None)));

        host.Rows<RoleAssignmentEntity>().Should().HaveCount(assignments);
        host.Rows<DirectGrantEntity>().Should().HaveCount(grants);
        host.Failures().Should().HaveCount(2).And.OnlyContain(r => r.Outcome == AuditOutcome.Denied && r.ActorId == "root");
    }

    [Fact]
    public async Task ScopeEscalation_ADelegateWithManageAccessCannotWidenItsScope()
    {
        await using var host = await Start(grants: ["invoices.read"]);
        ShouldSucceed(await host.As(Root, new GrantPermission(User("delegate"), "invoices.read", Tenants("A"))));
        ShouldSucceed(await host.As(Root, new GrantPermission(User("delegate"), "iam.access.manage", ScopeDto.None)));
        var failures = host.Failures().Count;

        ShouldBeDenied(await host.As("user:delegate", new GrantPermission(User("z"), "invoices.read", Tenants("A", "B"))));
        ShouldBeDenied(await host.As("user:delegate", new GrantPermission(User("z"), "invoices.read", AllTenants)));
        ShouldBeDenied(await host.As("user:delegate", new AssignRole(User("z"), "accountant", Tenants("A", "B"), null)));
        ShouldBeDenied(await host.As("user:delegate", new AssignRole(User("z"), "accountant", AllTenants, null)));

        host.Failures().Skip(failures).Should().HaveCount(4).And.OnlyContain(r => r.Outcome == AuditOutcome.Denied && r.ActorId == "delegate");
        host.DirectGrants("user:z").Should().BeEmpty();
        host.Assignments("user:z").Should().BeEmpty();
        ShouldSucceed(await host.As("user:delegate", new GrantPermission(User("z"), "invoices.read", Tenants("A"))));
    }

    [Fact]
    public async Task NoAdministratorExemption_AnAdministratorWithoutBusinessGrantsCannotGrantThem()
    {
        await using var host = await Start(grants: ["invoices.read"]);
        ShouldSucceed(await host.As(Root, new AssignRole(User("admin2"), "iam-administrator", ScopeDto.None, null)));

        ShouldBeDenied(await host.As("user:admin2", new GrantPermission(User("z"), "invoices.read", Tenants("A"))));
        ShouldBeDenied(await host.As("user:admin2", new AssignRole(User("z"), "accountant", Tenants("A"), null)));
        ShouldBeDenied(await host.As("user:admin2", new CreateRole("readers", "Readers", ["invoices.read"])));
        host.Failures().Should().HaveCount(3).And.OnlyContain(r => r.Outcome == AuditOutcome.Denied && r.ActorId == "admin2");
    }

    [Fact]
    public async Task Replay_ARestartWithTheConsumedNonceAndAChangedListAddsNothing()
    {
        await using (await Start(grants: ["invoices.read"]))
        {
        }

        await using var restarted = await Start(grants: ["invoices.read", "invoices.archive"]);

        restarted.Rows<BootstrapRunEntity>().Should().ContainSingle();
        restarted.DirectGrants(Root).Select(g => g.PermissionId).Should().BeEquivalentTo("invoices.read");
        restarted.Assignments(Root).Should().ContainSingle();
        restarted.Successes().Count(r => r.Operation == IamBootstrap.Operation).Should().Be(2);
        restarted.Logs.Entries.Should().Contain(e => e.Level == LogLevel.Warning && e.Message.Contains("not applied"));
    }

    [Fact]
    public async Task AuditedRecovery_ANewNonceRunsOnceWithItsListAndASecondNewNonceForTheSameSubjectToo()
    {
        await using (await Start(grants: ["invoices.read"]))
        {
        }

        await using (var recovered = await Start(nonce: "recovery-1", grants: ["invoices.read", "invoices.archive"]))
        {
            recovered.DirectGrants(Root).Count(g => g.PermissionId == "invoices.archive").Should().Be(1);
            var records = recovered.Successes().Where(r => r.Details?.Contains("\"nonce\":\"recovery-1\"") == true).ToList();
            records.Should().HaveCount(3).And.OnlyContain(r => r.Details!.Contains("\"run\":\"recovery\""));
        }

        await using (await Start(nonce: "recovery-1", grants: ["invoices.read", "invoices.archive"]))
        {
        }

        await using var second = await Start(nonce: "recovery-2", grants: ["invoices.archive"]);

        second.Rows<BootstrapRunEntity>().Select(r => r.Nonce).Should().BeEquivalentTo("initial", "recovery-1", "recovery-2");
        second.Rows<BootstrapRunEntity>().Should().OnlyContain(r => r.SubjectKind == "user" && r.SubjectId == "root");
        second.Assignments(Root).Should().HaveCount(3, "each run assigns once; no subject uniqueness conflict (DEC-15)");
        second.DirectGrants(Root).Select(g => (g.PermissionId, g.Provenance)).Should().BeEquivalentTo(new[]
        {
            ("invoices.read", "bootstrap:initial"),
            ("invoices.read", "bootstrap:recovery-1"),
            ("invoices.archive", "bootstrap:recovery-1"),
            ("invoices.archive", "bootstrap:recovery-2")
        });
        second.Failures().Should().BeEmpty();
    }

    public static TheoryData<string, string, string> InvalidGrants => new()
    {
        { "invoices.unknown", "unknown", "invoices.unknown" },
        { "Not A Valid Id!", "malformed", "1" },
        { "iam.access.manage", "management", "iam.access.manage" },
        { "invoices.export", "missing", "invoices.export" }
    };

    [Theory]
    [MemberData(nameof(InvalidGrants))]
    public async Task AtomicFailure_AnInvalidGrantWritesNothing_LeavesOneFailureRecord_AndFailsTheStart(string grant, string key, string value)
    {
        if (key == "missing")
        {
            // Registered earlier, absent now: the catalog marks it Missing.
            await using (await Start(nonce: "seed", permissions: a => a.AddPermission<ExportInvoices>()))
            {
            }
        }

        var baseline = (Runs: Count<BootstrapRunEntity>(), Assignments: Count<RoleAssignmentEntity>(), Grants: Count<DirectGrantEntity>());
        await using var host = ManagementHost.Create(bootstrapSubject: Root, nonce: "fresh", grants: ["invoices.read", grant], path: _path);
        var successesBefore = host.Successes().Count(r => r.Operation == IamBootstrap.Operation);

        var start = () => host.StartAsync();

        var thrown = await start.Should().ThrowAsync<IamBootstrapValidationException>();
        thrown.Which.AuditFailureDetails[key].Should().Be(value);
        thrown.Which.Message.Should().NotContain(key == "malformed" ? grant : "\u0000");

        // A fresh scope and context: nothing of the run, one independent failure record.
        Count<BootstrapRunEntity>().Should().Be(baseline.Runs);
        Count<RoleAssignmentEntity>().Should().Be(baseline.Assignments);
        Count<DirectGrantEntity>().Should().Be(baseline.Grants);
        host.Successes().Count(r => r.Operation == IamBootstrap.Operation).Should().Be(successesBefore);
        var failure = host.Failures().Should().ContainSingle().Subject;
        failure.Should().Match<AuditRecord>(r => r.Operation == IamBootstrap.Operation && r.Outcome == AuditOutcome.Failed
            && r.ReasonCode == "bootstrap.validation-failed" && r.Source == AuditRecordSource.FinalOutcome);
        var details = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(failure.Details!)!;
        details[key].Should().Be(value);
        details["error"].Should().Be(nameof(IamBootstrapValidationException));
        failure.Details.Should().NotContain("Not A Valid Id!", "a malformed value is reported by position only");

        // A later valid start with the same nonce succeeds.
        await using var fixedHost = await Start(nonce: "fresh", grants: ["invoices.read"]);
        fixedHost.Rows<BootstrapRunEntity>().Should().Contain(r => r.Nonce == "fresh");
        fixedHost.Failures().Should().ContainSingle("the earlier failure only");
    }

    [Fact]
    public async Task AMalformedSubjectFailsValidationWithoutItsValue()
    {
        await using var host = ManagementHost.Create(bootstrapSubject: "robot-without-kind", path: _path);

        await ((Func<Task>)host.StartAsync).Should().ThrowAsync<IamBootstrapValidationException>();

        host.Rows<BootstrapRunEntity>().Should().BeEmpty();
        var failure = host.Failures().Should().ContainSingle().Subject;
        failure.Details.Should().Contain("\"subject\":\"malformed\"").And.NotContain("robot-without-kind");
    }

    [Fact]
    public async Task NoAutomaticGrants_APermissionRegisteredAfterBootstrapIsHeldByNobody()
    {
        await using (var first = await Start(grants: ["invoices.read"]))
        {
            ShouldSucceed(await first.As(Root, new AssignRole(User("admin2"), "iam-administrator", ScopeDto.None, null)));
        }

        await using var later = await Start(permissions: a => a.AddPermission<ExportInvoices>());

        later.Rows<CatalogPermission>().Should().Contain(p => p.PermissionId == "invoices.export");
        later.Rows<DirectGrantEntity>().Should().NotContain(g => g.PermissionId == "invoices.export");
        later.Rows<RolePermission>().Should().NotContain(p => p.PermissionId == "invoices.export");
        (await later.GrantsOf<ExportInvoices>(Root)).Should().BeEmpty();
        (await later.GrantsOf<ExportInvoices>("user:admin2")).Should().BeEmpty();
        ShouldBeDenied(await later.As(Root, new GrantPermission(User("z"), "invoices.export", ScopeDto.None)));
    }

    [Fact]
    public async Task RevokeThenRestart_DoesNotReassign_AndWarns()
    {
        await using (var first = await Start())
        {
            ShouldSucceed(await first.As(Root, new RevokeAssignment(first.Assignments(Root).Single().AssignmentId.ToString())));
        }

        await using var restarted = await Start();

        restarted.Assignments(Root).Should().BeEmpty();
        restarted.Rows<BootstrapRunEntity>().Should().ContainSingle();
        restarted.Logs.Entries.Should().Contain(e => e.Level == LogLevel.Warning && e.Message.Contains("no longer holds"));
    }

    [Fact]
    public async Task ConcurrentHosts_ProduceOneRun_OneAssignment_OneGrantPerPermission_AndTheLoserLeavesNothing()
    {
        var barrier = new ClaimBarrier(parties: 2);
        await using var first = ManagementHost.Create(bootstrapSubject: Root, grants: ["invoices.read", "invoices.archive"], path: _path, interceptor: barrier);
        await using var second = ManagementHost.Create(bootstrapSubject: Root, grants: ["invoices.read", "invoices.archive"], path: _path, interceptor: barrier);
        await first.Host.Provider.GetRequiredService<IamCatalogSync>().StartAsync(default);
        await second.Host.Provider.GetRequiredService<IamCatalogSync>().StartAsync(default);

        var results = await Task.WhenAll(first.Bootstrap.RunAsync(default), second.Bootstrap.RunAsync(default));

        foreach (var result in results)
            ShouldSucceed(result);
        results.Select(r => r.Match(o => o, _ => default)).Should().BeEquivalentTo([BootstrapOutcome.Completed, BootstrapOutcome.LostRace]);
        barrier.Arrived.Should().Be(2, "both hosts reached the claim");

        first.Rows<BootstrapRunEntity>().Should().ContainSingle();
        first.Assignments(Root).Should().ContainSingle();
        first.DirectGrants(Root).Select(g => g.PermissionId).Should().BeEquivalentTo("invoices.read", "invoices.archive");
        var records = first.Successes().Where(r => r.Operation == IamBootstrap.Operation).ToList();
        records.Should().HaveCount(3);
        records.Select(r => r.OperationId).Distinct().Should().ContainSingle().Which.Should().Be(first.Rows<BootstrapRunEntity>().Single().AuditEntryId!.Value);
        first.Failures().Should().BeEmpty("a lost race is not a failed security operation");
        (first.Logs.Entries.Concat(second.Logs.Entries)).Should().Contain(e => e.Level == LogLevel.Information && e.Message.Contains("concurrent host"));
    }

    /// <summary>Row count from a new connection (no DI scope, no context of any host).</summary>
    private int Count<T>() where T : class => File.Exists(_path) ? CountWith<T>($"Data Source={_path};Pooling=False") : 0;

    private static int CountWith<T>(string connectionString) where T : class
    {
        using var connection = new Microsoft.Data.Sqlite.SqliteConnection(connectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT COUNT(*) FROM \"{TableOf<T>()}\"";
        try
        {
            return Convert.ToInt32(command.ExecuteScalar());
        }
        catch (Microsoft.Data.Sqlite.SqliteException)
        {
            return 0;
        }
    }

    private static string TableOf<T>() => typeof(T).Name switch
    {
        nameof(BootstrapRunEntity) => "BootstrapRuns",
        nameof(RoleAssignmentEntity) => "RoleAssignments",
        nameof(DirectGrantEntity) => "DirectGrants",
        _ => throw new ArgumentOutOfRangeException(typeof(T).Name)
    };
}

/// <summary>Holds each host's <c>BootstrapRuns</c> claim until every party reached it, so both pass the consumed-nonce check first.</summary>
internal sealed class ClaimBarrier(int parties) : DbCommandInterceptor
{
    private readonly TaskCompletionSource _all = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _arrived;

    public int Arrived => Volatile.Read(ref _arrived);

    public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        await Arrive(command);
        return result;
    }

    public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        await Arrive(command);
        return result;
    }

    private async Task Arrive(DbCommand command)
    {
        if (!command.CommandText.Contains("INSERT INTO \"BootstrapRuns\"", StringComparison.Ordinal))
            return;
        if (Interlocked.Increment(ref _arrived) >= parties)
            _all.TrySetResult();
        await _all.Task.WaitAsync(TimeSpan.FromSeconds(10));
    }
}
