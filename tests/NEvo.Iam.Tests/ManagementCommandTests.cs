using System.ComponentModel.DataAnnotations;
using LanguageExt;
using NEvo.Audit;
using NEvo.Audit.EntityFramework;
using NEvo.Authorization;
using NEvo.Authorization.Extensibility;
using NEvo.Iam.Management;
using NEvo.Transactions;
using Microsoft.Extensions.DependencyInjection;
using static NEvo.Iam.Tests.ManagementHost;

namespace NEvo.Iam.Tests;

/// <summary>The IAM management commands and queries: authorization, audit, validation and anti-escalation (AC8, DEC-15, DEC-17).</summary>
public sealed class ManagementCommandTests
{
    private const string Root = "user:root";

    private static async Task<ManagementHost> Start(params string[] grants)
    {
        var host = ManagementHost.Create(bootstrapSubject: Root, grants: grants);
        await host.StartAsync();
        return host;
    }

    private static void ShouldBeDenied(Either<Exception, Unit> result)
    {
        result.IsLeft.Should().BeTrue();
        result.IfLeft(e => e.Should().BeAssignableTo<UnauthorizedAccessException>(e.ToString()));
    }

    private static void ShouldBeInvalid(Either<Exception, Unit> result)
    {
        result.IsLeft.Should().BeTrue();
        result.IfLeft(e => e.Should().BeOfType<ValidationException>(e.ToString()));
    }

    private static void ShouldSucceed<T>(Either<Exception, T> result)
        => result.IsRight.Should().BeTrue(result.Match(_ => "", e => e.ToString()));

    [Fact]
    public async Task FreshHost_SyncProvisionsTheAdministrator_BootstrapAssignsIt_AndItsHolderManagesIam()
    {
        await using var host = ManagementHost.Create(bootstrapSubject: Root);
        host.Rows<RoleEntity>().Should().BeEmpty("the database starts empty");

        await host.StartAsync();

        host.Rows<RoleEntity>().Should().Contain(r => r.RoleId == "iam-administrator" && r.IsSystem);
        host.Assignments(Root).Should().ContainSingle(a => a.RoleId == "iam-administrator");

        ShouldSucceed(await host.As(Root, new CreateRole("auditor", "Auditor", ["iam.audit.read", "iam.roles.read"])));
        ShouldSucceed(await host.As(Root, new AssignRole(User("bob"), "auditor", ScopeDto.None, null)));
        ShouldSucceed(await host.As(Root, new AssignRole(User("carol"), "iam-administrator", ScopeDto.None, null)));

        var log = await host.Query(Root, new GetAuditLog(null, 500));
        ShouldSucceed(log);
        var entries = log.Match(e => e, _ => []);
        entries.Should().Contain(e => e.Operation == "iam.roles.create" && e.Action == "iam.role.created" && e.Target == "auditor" && e.Actor == new SubjectRef("user", "root"));
        entries.Where(e => e.Operation == "iam.access.assign-role" && e.Action == "iam.role.assigned").Select(e => e.Target)
            .Should().BeEquivalentTo("user:bob", "user:carol");
        entries.Should().Contain(e => e.Operation == "iam.bootstrap" && e.Action == "iam.bootstrap.role-assigned");
        entries.Should().OnlyContain(e => e.Outcome == "Succeeded" && e.Source == "Operation");

        // Each change has its own operation's record; the assignee of the IAM role can now read the log.
        host.Successes().Where(r => r.Operation.StartsWith("iam.roles.", StringComparison.Ordinal) || r.Operation.StartsWith("iam.access.", StringComparison.Ordinal))
            .Select(r => r.OperationId).Distinct().Should().HaveCount(3);
        ShouldSucceed(await host.Query("user:bob", new GetAuditLog(null, 10)));
        ShouldSucceed(await host.Query("user:carol", new GetRoles()));
    }

    [Fact]
    public async Task AC8_ManagementWithoutThePermissionIsDenied_AndTheDenialIsAudited()
    {
        await using var host = await Start();

        var result = await host.As("user:eve", new CreateRole("sneaky", "Sneaky", []));

        ShouldBeDenied(result);
        host.Rows<RoleEntity>().Should().NotContain(r => r.RoleId == "sneaky");
        var denial = host.Failures().Should().ContainSingle().Subject;
        denial.Should().Match<AuditRecord>(r => r.Outcome == AuditOutcome.Denied && r.ReasonCode == "permission-denied"
            && r.Operation == "iam.roles.create" && r.ActorKind == "user" && r.ActorId == "eve");

        (await host.Query("user:eve", new GetAuditLog(null, 10))).IsLeft.Should().BeTrue("reading the audit log needs iam.audit.read");
        host.Failures().Should().ContainSingle("queries are not audited operations");
    }

    [Fact]
    public async Task AC8_AnAdministratorCannotGrantBeyondTheirOwnGrants_AndEachRefusalIsAudited()
    {
        await using var host = await Start("invoices.read", "invoices.approve", "invoices.archive");
        const string admin = "user:admin";

        // The root delegates: the administrator role and invoices.read on tenant A only.
        ShouldSucceed(await host.As(Root, new AssignRole(User("admin"), "iam-administrator", ScopeDto.None, null)));
        ShouldSucceed(await host.As(Root, new GrantPermission(User("admin"), "invoices.read", Tenants("A"))));
        // A role with assignees outside the administrator's scope.
        ShouldSucceed(await host.As(Root, new CreateRole("clerk", "Clerk", ["invoices.approve"])));
        ShouldSucceed(await host.As(Root, new AssignRole(User("y"), "clerk", Tenants("B"), null)));
        var before = (Assignments: host.Rows<RoleAssignmentEntity>().Count, Grants: host.Rows<DirectGrantEntity>().Count, Roles: host.Rows<RolePermission>().Count);
        var failuresBefore = host.Failures().Count;

        // Scope widening.
        ShouldBeDenied(await host.As(admin, new GrantPermission(User("x"), "invoices.read", Tenants("A", "B"))));
        ShouldBeDenied(await host.As(admin, new GrantPermission(User("x"), "invoices.read", AllTenants)));
        ShouldBeDenied(await host.As(admin, new AssignRole(User("x"), "accountant", Tenants("A", "B"), null)));
        // Another permission.
        ShouldBeDenied(await host.As(admin, new GrantPermission(User("x"), "invoices.archive", ScopeDto.None)));
        // A role edit affecting an existing assignee (clerk on tenant B gains invoices.read@B).
        ShouldBeDenied(await host.As(admin, new UpdateRolePermissions("clerk", ["invoices.approve", "invoices.read"])));

        host.Rows<RoleAssignmentEntity>().Count.Should().Be(before.Assignments);
        host.Rows<DirectGrantEntity>().Count.Should().Be(before.Grants);
        host.Rows<RolePermission>().Count.Should().Be(before.Roles);
        var refusals = host.Failures().Skip(failuresBefore).ToList();
        refusals.Should().HaveCount(5).And.OnlyContain(r => r.Outcome == AuditOutcome.Denied && r.ActorId == "admin" && r.ReasonCode == "permission-denied");
        refusals.Select(r => r.Operation).Should().BeEquivalentTo(
            "iam.access.grant-permission", "iam.access.grant-permission", "iam.access.assign-role", "iam.access.grant-permission", "iam.roles.update-permissions");

        // Within its own grants the administrator succeeds.
        ShouldSucceed(await host.As(admin, new GrantPermission(User("x"), "invoices.read", Tenants("A"))));
        ShouldSucceed(await host.As(admin, new AssignRole(User("x"), "accountant", Tenants("A"), null)));
    }

    [Fact]
    public async Task AC8_NoCredentialMaterialAppearsInAuditRecords()
    {
        await using var host = await Start("invoices.read");
        ShouldSucceed(await host.As(Root, new GrantPermission(User("x"), "invoices.read", Tenants("A"))));
        ShouldBeDenied(await host.As("user:eve", new GrantPermission(User("x"), "invoices.read", Tenants("A"))));

        var records = host.Audits();
        records.Should().NotBeEmpty();
        foreach (var record in records)
        {
            var text = string.Join("|", record.Operation, record.Action, record.Target, record.ReasonCode, record.Details);
            text.Should().NotContainAny("Data Source", host.Host.DatabasePath, "password", "secret");
            var details = record.Details is null ? [] : System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(record.Details)!.Keys.ToList();
            details.Where(AuditRedaction.IsSensitiveName).Should().BeEmpty("IAM detail keys never name credential material");
        }
    }

    [Fact]
    public async Task DEC15_OneSubjectHoldsSeveralAssignmentsAndGrants_AndKindsStaySeparate()
    {
        await using var host = await Start("invoices.read", "invoices.approve", "invoices.archive");

        ShouldSucceed(await host.As(Root, new AssignRole(User("x"), "accountant", Tenants("A"), null)));
        ShouldSucceed(await host.As(Root, new AssignRole(User("x"), "accountant", Tenants("B"), null)));
        ShouldSucceed(await host.As(Root, new GrantPermission(User("x"), "invoices.approve", Tenants("C"))));
        ShouldSucceed(await host.As(Root, new GrantPermission(User("x"), "invoices.archive", ScopeDto.None)));
        ShouldSucceed(await host.As(Root, new GrantPermission(new SubjectRef("service", "x"), "invoices.archive", ScopeDto.None)));

        var access = (await host.Query(Root, new GetSubjectAccess(User("x")))).Match(a => a, e => throw e);
        access.Assignments.Should().HaveCount(2);
        access.Assignments.Select(a => a.Scope.Dimensions["tenant"].Values!.Single()).Should().BeEquivalentTo("A", "B");
        access.Grants.Should().HaveCount(2).And.OnlyContain(g => g.Provenance == "management");
        access.EffectiveGrants.Should().HaveCount(4);
        access.EffectiveGrants.Where(g => g.Source == "role-assignment").Should().HaveCount(2).And.OnlyContain(g => g.RoleId == "accountant" && g.SourceId != null);
        access.EffectiveGrants.Where(g => g.Source == "direct-grant").Select(g => g.SourceId).Should().BeEquivalentTo(access.Grants.Select(g => g.GrantId));

        var service = (await host.Query(Root, new GetSubjectAccess(new SubjectRef("service", "x")))).Match(a => a, e => throw e);
        service.Assignments.Should().BeEmpty();
        service.EffectiveGrants.Should().ContainSingle(g => g.Permission == "invoices.archive");
        (await host.GrantsOf<TenantRead>("service:x")).Should().BeEmpty("user:x grants never reach service:x");
        (await host.GrantsOf<TenantRead>("user:x")).Select(TenantsOf).SelectMany(t => t).Should().BeEquivalentTo("A", "B");
    }

    [Fact]
    public async Task Validation_UnknownPermission_UndeclaredDimension_AndANonSubsetRestriction_AreRejectedAndAudited()
    {
        await using var host = await Start("invoices.read", "invoices.approve", "invoices.archive");
        ShouldSucceed(await host.As(Root, new CreateRole("clerk", "Clerk", ["invoices.read", "invoices.approve"])));
        var grants = host.Rows<DirectGrantEntity>().Count;
        var assignments = host.Rows<RoleAssignmentEntity>().Count;
        var failures = host.Failures().Count;

        ShouldBeInvalid(await host.As(Root, new GrantPermission(User("x"), "invoices.unknown", ScopeDto.None)));
        ShouldBeInvalid(await host.As(Root, new GrantPermission(User("x"), "Not An Id", ScopeDto.None)));
        ShouldBeInvalid(await host.As(Root, new GrantPermission(User("x"), "invoices.archive", Tenants("A"))));
        ShouldBeInvalid(await host.As(Root, new GrantPermission(User("x"), "invoices.read", ScopeDto.None)));
        ShouldBeInvalid(await host.As(Root, new AssignRole(User("x"), "clerk", Tenants("A"),
            new Dictionary<string, ScopeDto> { ["invoices.approve"] = Tenants("B") })));
        ShouldBeInvalid(await host.As(Root, new AssignRole(User("x"), "archivist", Tenants("A"), null)));
        ShouldBeInvalid(await host.As(Root, new AssignRole(User("x"), "no-such-role", ScopeDto.None, null)));
        ShouldBeInvalid(await host.As(Root, new CreateRole("clerk", "Duplicate", [])));
        ShouldBeInvalid(await host.As(Root, new AssignRole(new SubjectRef("robot", "x"), "clerk", Tenants("A"), null)));

        host.Rows<DirectGrantEntity>().Count.Should().Be(grants);
        host.Rows<RoleAssignmentEntity>().Count.Should().Be(assignments);
        host.Failures().Skip(failures).Should().HaveCount(9).And.OnlyContain(r => r.Outcome == AuditOutcome.Failed && r.ReasonCode == "validation");

        // A restriction that narrows is accepted, and normalization applies it.
        ShouldSucceed(await host.As(Root, new AssignRole(User("x"), "clerk", Tenants("A", "B"),
            new Dictionary<string, ScopeDto> { ["invoices.approve"] = Tenants("B") })));
        (await host.GrantsOf<ApproveInvoices>("user:x")).Select(TenantsOf).Should().ContainSingle().Which.Should().BeEquivalentTo(["B"]);
        (await host.GrantsOf<TenantRead>("user:x")).Select(TenantsOf).Should().ContainSingle().Which.Should().BeEquivalentTo(["A", "B"]);
    }

    [Fact]
    public async Task RevokeCommandsRemoveAccessAndAreAudited()
    {
        await using var host = await Start("invoices.read");
        ShouldSucceed(await host.As(Root, new AssignRole(User("x"), "accountant", Tenants("A"), null)));
        ShouldSucceed(await host.As(Root, new GrantPermission(User("x"), "invoices.read", Tenants("B"))));
        var assignment = host.Assignments("user:x").Single();
        var grant = host.DirectGrants("user:x").Single();

        ShouldSucceed(await host.As(Root, new RevokeAssignment(assignment.AssignmentId.ToString())));
        ShouldSucceed(await host.As(Root, new RevokeGrant(grant.GrantId.ToString())));
        ShouldBeInvalid(await host.As(Root, new RevokeGrant(grant.GrantId.ToString())));

        (await host.GrantsOf<TenantRead>("user:x")).Should().BeEmpty();
        host.Successes().Select(r => r.Action).Should().Contain(["iam.role.assignment-revoked", "iam.permission.grant-revoked"]);
        host.Successes().Single(r => r.Action == "iam.role.assignment-revoked").Target.Should().Be("user:x");
    }

    [Fact]
    public async Task RoleTemplateProposals_AreListed_AppliedWithAntiEscalation_AndDismissed()
    {
        await using var host = await Start("invoices.read", "invoices.approve");
        ShouldSucceed(await host.As(Root, new AssignRole(User("y"), "accountant", Tenants("B"), null)));
        var apply = await SeedProposal(host, "accountant", ["invoices.approve", "invoices.read"]);
        var dismiss = await SeedProposal(host, "archivist", ["invoices.archive", "invoices.export"]);

        var roles = (await host.Query(Root, new GetRoles())).Match(r => r, e => throw e);
        roles.Single(r => r.RoleId == "accountant").PendingProposals.Should().ContainSingle(p => p.ProposalId == apply.ToString());
        roles.Single(r => r.RoleId == "iam-administrator").IsSystem.Should().BeTrue();

        // An administrator holding invoices.approve only on A cannot apply it: the assignee on B would gain approve@B.
        ShouldSucceed(await host.As(Root, new AssignRole(User("admin"), "iam-administrator", ScopeDto.None, null)));
        ShouldSucceed(await host.As(Root, new GrantPermission(User("admin"), "invoices.approve", Tenants("A"))));
        ShouldBeDenied(await host.As("user:admin", new ApplyRoleTemplateProposal(apply.ToString())));

        ShouldSucceed(await host.As(Root, new ApplyRoleTemplateProposal(apply.ToString())));
        ShouldSucceed(await host.As(Root, new DismissRoleTemplateProposal(dismiss.ToString())));
        ShouldBeInvalid(await host.As(Root, new DismissRoleTemplateProposal(apply.ToString())));
        ShouldBeInvalid(await host.As(Root, new UpdateRolePermissions("iam-administrator", ["iam.audit.read"])));

        host.Rows<RolePermission>().Where(p => p.RoleId == "accountant").Select(p => p.PermissionId).Should().BeEquivalentTo("invoices.read", "invoices.approve");
        host.Rows<RolePermission>().Where(p => p.RoleId == "archivist").Select(p => p.PermissionId).Should().BeEquivalentTo("invoices.archive");
        host.Rows<RoleTemplateProposal>().Select(p => p.Status).Should().BeEquivalentTo([ProposalStatus.Applied, ProposalStatus.Dismissed]);
        (await host.GrantsOf<ApproveInvoices>("user:y")).Select(TenantsOf).Should().ContainSingle().Which.Should().BeEquivalentTo(["B"]);
        host.Successes().Select(r => r.Action).Should().Contain(["iam.role-template.proposal-applied", "iam.role-template.proposal-dismissed"]);
    }

    [Fact]
    public async Task Queries_ReadTheCatalog_AndNeedTheirPermissions()
    {
        await using var host = await Start();

        var catalog = (await host.Query(Root, new GetCatalog())).Match(c => c, e => throw e);
        catalog.Permissions.Should().Contain(p => p.Permission == "invoices.read" && p.Dimensions.SequenceEqual(new[] { "tenant" }) && p.Status == "Active" && p.Source == "tests");

        (await host.Query("user:eve", new GetCatalog())).IsLeft.Should().BeTrue();
        (await host.Query("user:eve", new GetRoles())).IsLeft.Should().BeTrue();
        (await host.Query("user:eve", new GetSubjectAccess(User("x")))).IsLeft.Should().BeTrue();
        (await host.Query(Root, new GetAuditLog(null, 0))).IsLeft.Should().BeTrue("take must be 1-1000");
    }

    [Fact]
    public async Task GetAuditLog_PagesFromATimestamp_OldestFirst()
    {
        await using var host = await Start("invoices.read");
        ShouldSucceed(await host.As(Root, new GrantPermission(User("x"), "invoices.read", Tenants("A"))));
        ShouldSucceed(await host.As(Root, new GrantPermission(User("y"), "invoices.read", Tenants("A"))));

        var all = (await host.Query(Root, new GetAuditLog(null, 1000))).Match(e => e, e => throw e);
        all.Select(e => e.RecordedAt).Should().BeInAscendingOrder();
        var last = all[^1];
        var page = (await host.Query(Root, new GetAuditLog(last.RecordedAt, 10))).Match(e => e, e => throw e);
        page.Should().Contain(e => e.Id == last.Id).And.OnlyContain(e => e.RecordedAt >= last.RecordedAt);
        (await host.Query(Root, new GetAuditLog(null, 2))).Match(e => e, e => throw e).Should().HaveCount(2);
    }

    private static async Task<Guid> SeedProposal(ManagementHost host, string template, string[] permissions)
    {
        var id = Guid.NewGuid();
        await using var scope = host.Host.Scope();
        var result = await scope.ServiceProvider.GetRequiredService<IAuditedExecutor>().ExecuteAsync<IServiceProvider, Unit>(
            "test.seed-proposal", new TransactionPolicy(StoreKey: IamPersistence.StoreKey), async (sp, token) =>
            {
                var db = sp.GetRequiredService<IamDbContext>();
                db.Add(new RoleTemplateProposal
                {
                    Id = id, TemplateId = template, RoleId = template, TemplateHash = $"hash-{id:N}", DisplayName = template,
                    Permissions = System.Text.Json.JsonSerializer.Serialize(permissions), Status = ProposalStatus.Pending, CreatedAt = DateTimeOffset.UtcNow
                });
                sp.GetRequiredService<IAuditLog>().Record(new AuditEvent("test.seed-proposal"));
                await db.SaveChangesAsync(token);
                return Unit.Default;
            });
        result.IsRight.Should().BeTrue(result.Match(_ => "", e => e.ToString()));
        return id;
    }
}
