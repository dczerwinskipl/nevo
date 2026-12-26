using NEvo.Audit;
using NEvo.Audit.EntityFramework;
using NEvo.Iam.Management;
using static NEvo.Iam.Tests.ManagementHost;
using static NEvo.Iam.Tests.RoleConcurrencyScenario;

namespace NEvo.Iam.Tests;

/// <summary>
/// Role concurrency (architecture §7d) with genuinely concurrent transactions on SQL Server, each operation with its own
/// scope, context and transaction (C1–C4). One operation is held at its revision-advance save while the other commits.
/// </summary>
[Trait("Category", "SqlServer")]
public sealed class RoleConcurrencySqlServerTests
{
    private static readonly string[] ReducedAdministrator = ["iam.access.manage", "iam.access.read", "iam.catalog.read", "iam.roles.manage", "iam.roles.read"];

    [SqlServerTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnAssignmentHeldWhileARoleEditCommits_Conflicts_AndIsDeniedWhenRepeated(bool readCommittedSnapshot)
    {
        await using var database = await SqlServerDatabase.CreateAsync(readCommittedSnapshot);
        var hold = new HoldAtAdvance();
        await using var host = Create(database, hold);
        await SetUp(host);
        var assign = new AssignRole(User("z"), "clerk", Tenants("B"), null);

        var (assigned, edited) = await hold.Interleave(
            () => host.As(X, assign),
            () => host.As(Y, new UpdateRolePermissions("clerk", ["invoices.read", "invoices.approve"])));

        ShouldSucceed(edited);
        ShouldConflict(assigned, "clerk");
        host.PermissionsOf("clerk").Should().Equal("invoices.approve", "invoices.read");
        host.Assignments(Z).Should().BeEmpty();
        host.Successes().Should().NotContain(r => r.Operation == "iam.access.assign-role");
        host.Conflicts().Should().ContainSingle().Which.Outcome.Should().Be(AuditOutcome.Failed);
        ShouldBeDenied(await host.As(X, assign));
        host.Assignments(Z).Should().BeEmpty();
    }

    [SqlServerTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARoleEditHeldWhileAnAssignmentCommits_Conflicts_AndIsDeniedWhenRepeated(bool readCommittedSnapshot)
    {
        await using var database = await SqlServerDatabase.CreateAsync(readCommittedSnapshot);
        var hold = new HoldAtAdvance();
        await using var host = Create(database, hold);
        await SetUp(host);
        var edit = new UpdateRolePermissions("clerk", ["invoices.read", "invoices.approve"]);

        var (edited, assigned) = await hold.Interleave(
            () => host.As(Y, edit),
            () => host.As(X, new AssignRole(User("z"), "clerk", Tenants("B"), null)));

        ShouldSucceed(assigned);
        ShouldConflict(edited, "clerk");
        host.PermissionsOf("clerk").Should().Equal("invoices.read");
        (await host.GrantsOf<ApproveInvoices>(Z)).Should().BeEmpty("neither actor may give invoices.approve on tenant B");
        host.Successes().Should().NotContain(r => r.Operation == "iam.roles.update-permissions");
        host.Conflicts().Should().ContainSingle().Which.Outcome.Should().Be(AuditOutcome.Failed);
        ShouldBeDenied(await host.As(Y, edit));
        host.PermissionsOf("clerk").Should().Equal("invoices.read");
    }

    [SqlServerTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AProposalHeldWhileAnAssignmentCommits_Conflicts_StaysPending_AndIsDeniedWhenRepeated(bool readCommittedSnapshot)
    {
        await using var database = await SqlServerDatabase.CreateAsync(readCommittedSnapshot);
        var hold = new HoldAtAdvance();
        await using var host = Create(database, hold);
        await SetUp(host);
        var proposal = await host.SeedProposal("accountant", "invoices.read", "invoices.approve");
        var apply = new ApplyRoleTemplateProposal(proposal.ToString());

        var (applied, assigned) = await hold.Interleave(
            () => host.As(Y, apply),
            () => host.As(X, new AssignRole(User("z"), "accountant", Tenants("B"), null)));

        ShouldSucceed(assigned);
        ShouldConflict(applied, "accountant");
        host.PermissionsOf("accountant").Should().Equal("invoices.read");
        host.Rows<RoleTemplateProposal>().Single(p => p.Id == proposal).Status.Should().Be(ProposalStatus.Pending);
        (await host.GrantsOf<ApproveInvoices>(Z)).Should().BeEmpty();
        host.Conflicts().Should().ContainSingle().Which.Outcome.Should().Be(AuditOutcome.Failed);
        ShouldBeDenied(await host.As(Y, apply));
        host.Rows<RoleTemplateProposal>().Single(p => p.Id == proposal).Status.Should().Be(ProposalStatus.Pending);
    }

    [SqlServerFact]
    public async Task ABootstrapHeldWhileAnAdministratorProposalCommits_Conflicts_RollsItsClaimBack_AndTheNextStartCompletes()
    {
        await using var database = await SqlServerDatabase.CreateAsync();
        var hold = new HoldAtAdvance();
        await using var host = Create(database);
        await host.StartAsync();
        var proposal = await host.SeedProposal("iam-administrator", ReducedAdministrator);
        await using var recovering = Create(database, hold, bootstrapSubject: "user:second", nonce: "second");

        var (started, applied) = await hold.Interleave(
            () => Start(recovering),
            () => host.As(Root, new ApplyRoleTemplateProposal(proposal.ToString())));

        ShouldSucceed(applied);
        started.Should().NotBeNull("the conflict fails the start");
        started!.InnerException!.GetType().Name.Should().Be("IamConcurrencyConflictException", started.ToString());
        host.Rows<BootstrapRunEntity>().Should().NotContain(r => r.Nonce == "second");
        host.Assignments("user:second").Should().BeEmpty();
        host.Rows<RoleTemplateProposal>().Single(p => p.Id == proposal).Status.Should().Be(ProposalStatus.Applied);
        host.Conflicts().Should().ContainSingle().Which.Should().Match<AuditRecord>(r => r.Operation == IamBootstrap.Operation && r.Outcome == AuditOutcome.Failed);

        (await Start(recovering)).Should().BeNull("the next start runs the bootstrap again");
        host.Rows<BootstrapRunEntity>().Should().Contain(r => r.Nonce == "second");
        host.Assignments("user:second").Should().ContainSingle();
    }

    [SqlServerFact]
    public async Task AnAdministratorProposalHeldWhileABootstrapCommits_Conflicts_StaysPending_AndSucceedsWhenRepeated()
    {
        await using var database = await SqlServerDatabase.CreateAsync();
        var hold = new HoldAtAdvance();
        await using var host = Create(database, hold);
        await host.StartAsync();
        var proposal = await host.SeedProposal("iam-administrator", ReducedAdministrator);
        await using var recovering = Create(database, bootstrapSubject: "user:second", nonce: "second");
        var apply = new ApplyRoleTemplateProposal(proposal.ToString());

        var (applied, started) = await hold.Interleave(() => host.As(Root, apply), () => Start(recovering));

        started.Should().BeNull();
        ShouldConflict(applied, "iam-administrator");
        host.Assignments("user:second").Should().ContainSingle();
        host.Rows<RoleTemplateProposal>().Single(p => p.Id == proposal).Status.Should().Be(ProposalStatus.Pending);
        host.PermissionsOf("iam-administrator").Should().Contain("iam.audit.read");
        host.Conflicts().Should().ContainSingle().Which.Operation.Should().Be("iam.role-template-proposals.apply");

        ShouldSucceed(await host.As(Root, apply));
        host.PermissionsOf("iam-administrator").Should().Equal(ReducedAdministrator);
        host.Rows<RoleTemplateProposal>().Single(p => p.Id == proposal).Status.Should().Be(ProposalStatus.Applied);
    }

    private static async Task<Exception?> Start(ManagementHost host)
    {
        try
        {
            await host.Bootstrap.StartAsync(default);
            return null;
        }
        catch (InvalidOperationException exception)
        {
            return exception;
        }
    }

    private static ManagementHost Create(SqlServerDatabase database, HoldAtAdvance? hold = null, string bootstrapSubject = Root, string? nonce = null)
        => ManagementHost.Create(
            bootstrapSubject: bootstrapSubject, nonce: nonce, grants: bootstrapSubject == Root ? ["invoices.read", "invoices.approve"] : null,
            permissions: a => a.AddPermission<ApproveInvoices>(), interceptor: hold, sqlServer: database.ConnectionString);
}
