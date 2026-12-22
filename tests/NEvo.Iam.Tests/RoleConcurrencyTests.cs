using LanguageExt;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using NEvo.Audit;
using NEvo.Audit.EntityFramework;
using NEvo.Authorization;
using NEvo.Iam.Management;
using NEvo.Messaging.Cqrs.Commands;
using NEvo.Messaging.Transactions;
using NEvo.Transactions;
using static NEvo.Iam.Tests.ManagementHost;
using static NEvo.Iam.Tests.RoleConcurrencyScenario;

namespace NEvo.Iam.Tests;

public enum RoleParticipant
{
    Assignment,
    RoleEdit,
    Proposal,
    Bootstrap
}

/// <summary>
/// The role concurrency protocol (architecture §7d) on SQLite (C5–C8). SQLite serializes writers, so another participant is
/// simulated: the revision changes on the operation's own connection between its read and its advance.
/// </summary>
public sealed class RoleConcurrencyTests : IAsyncLifetime
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"nevo-iam-concurrency-{Guid.NewGuid():N}.db");

    public Task InitializeAsync() => Task.CompletedTask;

    public Task DisposeAsync()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { File.Delete(_path); } catch (IOException) { }
        return Task.CompletedTask;
    }

    [Theory]
    [InlineData(RoleParticipant.Assignment, "iam.access.assign-role", "clerk")]
    [InlineData(RoleParticipant.RoleEdit, "iam.roles.update-permissions", "clerk")]
    [InlineData(RoleParticipant.Proposal, "iam.role-template-proposals.apply", "accountant")]
    [InlineData(RoleParticipant.Bootstrap, "iam.bootstrap", "iam-administrator")]
    public async Task ARevisionChangedAfterTheRead_IsAConflict_AndNothingChanges(RoleParticipant participant, string operation, string roleId)
    {
        await using var setUp = Create();
        await SetUp(setUp);
        var proposal = await setUp.SeedProposal("accountant", "invoices.read", "invoices.archive");
        var interference = new AtAdvance();
        await using var host = Create(interference, nonce: participant == RoleParticipant.Bootstrap ? "second" : null);
        var before = State(setUp);
        var successes = setUp.Successes().Count;

        interference.Arm(AtAdvance.ChangeRevision);
        var result = await Run(host, participant, proposal);

        ShouldConflict(result, roleId);
        State(setUp).Should().Be(before);
        setUp.Successes().Should().HaveCount(successes);
        setUp.Failures().Should().ContainSingle().Which.Should().Match<AuditRecord>(r =>
            r.Operation == operation && r.Outcome == AuditOutcome.Failed && r.ReasonCode == "concurrency-conflict");
    }

    [Theory]
    [InlineData(RoleParticipant.Assignment)]
    [InlineData(RoleParticipant.RoleEdit)]
    [InlineData(RoleParticipant.Proposal)]
    public async Task AConflictIsNeverRetried_AndANewDispatchEvaluatesTheNewState(RoleParticipant participant)
    {
        await using var setUp = Create();
        await SetUp(setUp);
        var proposal = await setUp.SeedProposal("accountant", "invoices.read", "invoices.approve");
        var interference = new AtAdvance();
        await using var host = Create(interference, messaging: WithRetry);
        var role = participant == RoleParticipant.Proposal ? "accountant" : "clerk";
        var (actor, command) = participant switch
        {
            RoleParticipant.Assignment => (X, (Command)new AssignRole(User("z"), role, Tenants("B"), null)),
            RoleParticipant.RoleEdit => (Y, new UpdateRolePermissions(role, ["invoices.read", "invoices.approve"])),
            _ => (Y, new ApplyRoleTemplateProposal(proposal.ToString()))
        };

        interference.Arm(AtAdvance.ChangeRevision);
        ShouldConflict(await host.As(actor, command), role);
        interference.Advances.Should().Be(1, "the engine does not repeat a conflict");

        // Another participant commits, after which the same command is no longer allowed.
        ShouldSucceed(participant == RoleParticipant.Assignment
            ? await setUp.As(Y, new UpdateRolePermissions(role, ["invoices.read", "invoices.approve"]))
            : await setUp.As(X, new AssignRole(User("z"), role, Tenants("B"), null)));
        ShouldBeDenied(await host.As(actor, command));
    }

    [Fact]
    public async Task TheRetryConfigurationOfTheConflictTestIsInEffect()
    {
        await using var setUp = Create();
        await SetUp(setUp);
        var interference = new AtAdvance();
        await using var host = Create(interference, messaging: WithRetry);

        interference.Arm(_ => throw new TimeoutException("Injected transient fault."));
        ShouldSucceed(await host.As(X, new AssignRole(User("z"), "clerk", Tenants("B"), null)));

        interference.Advances.Should().Be(2, "a transient failure is retried");
    }

    [Fact]
    public async Task EachParticipantAdvancesTheRevisionByOne_AndRevocationAndDismissalDoNot()
    {
        await using var host = Create();
        await SetUp(host);
        long Revision(string roleId) => host.Rows<RoleEntity>().Single(r => r.RoleId == roleId).Revision;
        var administrator = Revision("iam-administrator");
        Revision("clerk").Should().Be(0, "a new role starts at 0");
        administrator.Should().Be(1, "the bootstrap run assigned the role");

        ShouldSucceed(await host.As(Root, new AssignRole(User("z"), "clerk", Tenants("B"), null)));
        Revision("clerk").Should().Be(1);
        ShouldSucceed(await host.As(Root, new UpdateRolePermissions("clerk", ["invoices.read", "invoices.archive"])));
        Revision("clerk").Should().Be(2);
        ShouldSucceed(await host.As(Root, new UpdateRolePermissions("clerk", ["invoices.read", "invoices.archive"])));
        Revision("clerk").Should().Be(3, "an edit that changes nothing advances too");
        ShouldSucceed(await host.As(Root, new UpdateRolePermissions("clerk", ["invoices.read"])));
        Revision("clerk").Should().Be(4);

        var apply = await host.SeedProposal("accountant", "invoices.read", "invoices.approve");
        var dismiss = await host.SeedProposal("accountant", "invoices.read");
        ShouldSucceed(await host.As(Root, new ApplyRoleTemplateProposal(apply.ToString())));
        Revision("accountant").Should().Be(1);
        ShouldSucceed(await host.As(Root, new DismissRoleTemplateProposal(dismiss.ToString())));
        ShouldSucceed(await host.As(Root, new RevokeAssignment(host.Assignments(Z).Single().AssignmentId.ToString())));
        ShouldSucceed(await host.As(Root, new RevokeGrant(host.DirectGrants(X).First().GrantId.ToString())));
        Revision("accountant").Should().Be(1);
        Revision("clerk").Should().Be(4);
        Revision("iam-administrator").Should().Be(administrator);
    }

    [Fact]
    public async Task TwoNestedAssignmentsOfOneRoleInOneTransactionBothSucceed()
    {
        await using var host = Create();
        await SetUp(host);

        await using var scope = host.Host.Scope();
        using var identity = scope.ServiceProvider.GetRequiredService<IExecutionIdentityScope>().Begin(ExecutionIdentity.For(Principal.ParseKey(Root)));
        var result = await scope.ServiceProvider.GetRequiredService<IAuditedExecutor>().ExecuteAsync<IServiceProvider, Unit>(
            "test.nested", new TransactionPolicy(StoreKey: IamPersistence.StoreKey), async (inner, token) =>
            {
                inner.GetRequiredService<IAuditLog>().Record(new AuditEvent("test.nested"));
                var dispatcher = inner.GetRequiredService<ICommandDispatcher>();
                var first = await dispatcher.DispatchAsync(new AssignRole(User("z"), "clerk", Tenants("B"), null), token);
                return first.IsLeft ? first : await dispatcher.DispatchAsync(new AssignRole(User("w"), "clerk", Tenants("B"), null), token);
            });

        ShouldSucceed(result);
        host.Assignments(Z).Should().ContainSingle();
        host.Assignments("user:w").Should().ContainSingle();
        host.Rows<RoleEntity>().Single(r => r.RoleId == "clerk").Revision.Should().Be(2);
    }

    private ManagementHost Create(AtAdvance? interceptor = null, string? nonce = null, Action<TransactionalMessagingOptions>? messaging = null)
        => ManagementHost.Create(
            bootstrapSubject: nonce is null ? Root : "user:second", nonce: nonce,
            grants: nonce is null ? ["invoices.read", "invoices.approve", "invoices.archive"] : null,
            path: _path, permissions: a => a.AddPermission<ApproveInvoices>(), interceptor: interceptor, messaging: messaging);

    private static void WithRetry(TransactionalMessagingOptions options)
    {
        options.DefaultRetryMode = TransactionRetryMode.Enabled;
        options.Retry.RetryOnConcurrencyConflict = true;
        options.Retry.ShouldRetry = (_, _) => true;
    }

    private static async Task<Either<Exception, Unit>> Run(ManagementHost host, RoleParticipant participant, Guid proposal) => participant switch
    {
        RoleParticipant.Assignment => await host.As(Root, new AssignRole(User("z"), "clerk", Tenants("B"), null)),
        RoleParticipant.RoleEdit => await host.As(Root, new UpdateRolePermissions("clerk", ["invoices.archive"])),
        RoleParticipant.Proposal => await host.As(Root, new ApplyRoleTemplateProposal(proposal.ToString())),
        _ => (await host.Bootstrap.RunAsync(default)).Map(_ => Unit.Default)
    };

    /// <summary>Everything a participant could change: roles, permissions, assignments, grants, proposals and bootstrap runs.</summary>
    private static string State(ManagementHost host)
        => string.Join("\n",
            host.Rows<RoleEntity>().Select(r => $"role {r.RoleId} {r.Revision} {r.DisplayName} {r.TemplateHash} {r.UpdatedAt:O}")
                .Concat(host.Rows<RolePermission>().Select(p => $"permission {p.RoleId} {p.PermissionId}"))
                .Concat(host.Rows<RoleAssignmentEntity>().Select(a => $"assignment {a.AssignmentId}"))
                .Concat(host.Rows<DirectGrantEntity>().Select(g => $"grant {g.GrantId}"))
                .Concat(host.Rows<RoleTemplateProposal>().Select(p => $"proposal {p.Id} {p.Status}"))
                .Concat(host.Rows<BootstrapRunEntity>().Select(r => $"run {r.Nonce}"))
                .Order(StringComparer.Ordinal));

    /// <summary>Counts the revision-advance saves and, once armed, interferes with the next one.</summary>
    private sealed class AtAdvance : SaveChangesInterceptor
    {
        private Action<DbContext>? _next;

        public int Advances { get; private set; }

        public void Arm(Action<DbContext> interference) => _next = interference;

        /// <summary>Another participant's advance, written on the operation's own connection and transaction.</summary>
        public static void ChangeRevision(DbContext context)
        {
            using var command = context.Database.GetDbConnection().CreateCommand();
            command.Transaction = context.Database.CurrentTransaction!.GetDbTransaction();
            command.CommandText = "UPDATE \"IamRoles\" SET \"Revision\" = \"Revision\" + 1";
            command.ExecuteNonQuery();
        }

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (RevisionAdvance.IsSaving(eventData.Context))
            {
                Advances++;
                var interference = Interlocked.Exchange(ref _next, null);
                interference?.Invoke(eventData.Context!);
            }

            return new(result);
        }
    }
}
