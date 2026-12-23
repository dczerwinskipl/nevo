using LanguageExt;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using NEvo.Authorization;
using NEvo.Authorization.Extensibility;
using NEvo.Iam.Management;
using static NEvo.Iam.Tests.ManagementHost;

namespace NEvo.Iam.Tests;

/// <summary>One computation of effective access (§7c, DEC-23): enforcement, inspection and anti-escalation agree.</summary>
public sealed class EffectiveAccessTests
{
    private const string Root = "user:root";

    private static async Task<ManagementHost> Start()
    {
        var host = ManagementHost.Create(bootstrapSubject: Root, grants: ["invoices.read", "invoices.approve", "invoices.archive"]);
        await host.StartAsync();
        return host;
    }

    private static void ShouldSucceed<T>(Either<Exception, T> result)
        => result.IsRight.Should().BeTrue(result.Match(_ => "", e => e.ToString()));

    /// <summary>A grant as a comparable text: permission, constraints and provenance (the id of the source is optional).</summary>
    private static string Key(Grant grant, bool withSourceId = true)
    {
        var constraints = string.Join(",", grant.Constraints.OrderBy(c => c.Key, StringComparer.Ordinal).Select(c => $"{c.Key}=" + c.Value switch
        {
            ScopeConstraint.Values v => "[" + string.Join("|", v.Items.Order(StringComparer.Ordinal)) + "]",
            _ => "*"
        }));
        var p = grant.Provenance;
        return $"{grant.Permission.Value}{{{constraints}}}@{p?.Source}/{p?.RoleId}/{(withSourceId ? p?.AssignmentId : "")}";
    }

    private static List<string> Keys(IEnumerable<Grant> grants, bool withSourceId = true) => [.. grants.Select(g => Key(g, withSourceId)).Order(StringComparer.Ordinal)];

    private static IPermissionRegistry Registry(ManagementHost host) => host.Host.Provider.GetRequiredService<IPermissionRegistry>();

    private static SubjectAccess Stored(ManagementHost host, string kind, string id)
        => host.Host.Read(db => IamEffectiveAccess.ReadSubjectAsync(db, kind, id, default).GetAwaiter().GetResult());

    private static async Task<List<Grant>> Enforced(ManagementHost host, string subject)
    {
        var all = new List<Grant>();
        all.AddRange(await host.GrantsOf<TenantRead>(subject));
        all.AddRange(await host.GrantsOf<Archive>(subject));
        all.AddRange(await host.GrantsOf<ApproveInvoices>(subject));
        return all;
    }

    private static List<Grant> Inspected(ManagementHost host, string subject)
    {
        var principal = Principal.ParseKey(subject);
        var kind = principal.Kind.ToString().ToLowerInvariant();
        return [.. IamEffectiveAccess.Evaluate(Stored(host, kind, principal.Id).Source, Registry(host)).Grants];
    }

    private static void Sql(ManagementHost host, string sql)
    {
        using var connection = new SqliteConnection($"Data Source={host.Host.DatabasePath};Pooling=False");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    [Fact]
    public async Task E1_EnforcementInspectionAndEvaluateAgreeOnAStoredMatrix()
    {
        await using var host = await Start();
        ShouldSucceed(await host.As(Root, new CreateRole("clerk", "Clerk", ["invoices.read", "invoices.approve"])));
        ShouldSucceed(await host.As(Root, new AssignRole(User("m"), "accountant", Tenants("A"), null)));
        ShouldSucceed(await host.As(Root, new AssignRole(User("m"), "accountant", Tenants("A", "B", "C"),
            new Dictionary<string, ScopeDto> { ["invoices.read"] = Tenants("B") })));
        ShouldSucceed(await host.As(Root, new AssignRole(User("m"), "clerk", AllTenants, null)));
        ShouldSucceed(await host.As(Root, new AssignRole(User("m"), "archivist", ScopeDto.None, null)));
        ShouldSucceed(await host.As(Root, new GrantPermission(User("m"), "invoices.read", Tenants("D"))));
        ShouldSucceed(await host.As(Root, new GrantPermission(User("m"), "invoices.archive", ScopeDto.None)));

        const string when = "'2026-01-01 00:00:00+00:00'";
        // An invalid restriction (not a subset of the scope), an unregistered permission and an empty set, stored as they could be after an upgrade.
        Sql(host, $"INSERT INTO RoleAssignments (AssignmentId, SubjectKind, SubjectId, RoleId, Scope, Restrictions, CreatedAt) VALUES " +
                  $"('{Guid.NewGuid()}', 'user', 'm', 'accountant', '{{\"tenant\":{{\"values\":[\"A\"]}}}}', '{{\"invoices.read\":{{\"tenant\":{{\"values\":[\"Z\"]}}}}}}', {when})");
        Sql(host, $"INSERT INTO DirectGrants (GrantId, SubjectKind, SubjectId, PermissionId, Constraints, CreatedAt) VALUES " +
                  $"('{Guid.NewGuid()}', 'user', 'm', 'ghost.permission', '{{}}', {when})");
        Sql(host, $"INSERT INTO DirectGrants (GrantId, SubjectKind, SubjectId, PermissionId, Constraints, CreatedAt) VALUES " +
                  $"('{Guid.NewGuid()}', 'user', 'm', 'invoices.read', '{{\"tenant\":{{\"values\":[]}}}}', {when})");

        var enforced = Keys(await Enforced(host, "user:m"));
        var evaluated = Keys(Inspected(host, "user:m"));
        var access = (await host.Query(Root, new GetSubjectAccess(User("m")))).Match(a => a, e => throw e);
        var reported = access.EffectiveGrants
            .Select(g => $"{g.Permission}{{{string.Join(",", g.Scope.Dimensions.OrderBy(d => d.Key, StringComparer.Ordinal).Select(d => $"{d.Key}=" + (d.Value.Unrestricted ? "*" : "[" + string.Join("|", d.Value.Values!.Order(StringComparer.Ordinal)) + "]")))}}}@{g.Source}/{g.RoleId}/{g.SourceId}")
            .Order(StringComparer.Ordinal).ToList();

        // The raw rows are really read: 5 assignments, 4 direct grants, and the two diagnostics they cause.
        access.Assignments.Should().HaveCount(5);
        access.Grants.Should().HaveCount(4);
        var diagnostics = IamEffectiveAccess.Evaluate(Stored(host, "user", "m").Source, Registry(host)).Diagnostics.Select(d => d.Kind).ToList();
        diagnostics.Should().Contain([GrantDiagnosticKind.RestrictionNotSubset, GrantDiagnosticKind.UnknownPermission]);

        enforced.Should().NotBeEmpty();
        evaluated.Should().Equal(enforced);
        reported.Should().Equal(evaluated, "scope and provenance of the inspection equal those of enforcement");
        evaluated.Should().NotContain(k => k.StartsWith("ghost.permission", StringComparison.Ordinal), "an unregistered permission gives nothing");
    }

    [Fact]
    public async Task E2_ACandidateIsExactlyWhatTheSubjectGainsOnCommit()
    {
        await using var host = await Start();
        var registry = Registry(host);

        // AssignRole, on a subject without and with existing access.
        ShouldSucceed(await host.As(Root, new GrantPermission(User("old"), "invoices.archive", ScopeDto.None)));
        foreach (var subject in new[] { "new", "old" })
        {
            var before = Keys(Inspected(host, $"user:{subject}"), withSourceId: false);
            var expected = Keys(IamEffectiveAccess.Evaluate(IamEffectiveAccess.OfAssignment(
                new RoleAssignment("candidate", "accountant", new Dictionary<string, ScopeConstraint> { ["tenant"] = new ScopeConstraint.Values(new System.Collections.Generic.HashSet<string> { "A", "B" }) },
                    new Dictionary<PermissionId, IReadOnlyDictionary<string, ScopeConstraint>>()),
                [TenantRead.Descriptor.Id]), registry).Grants, withSourceId: false);
            ShouldSucceed(await host.As(Root, new AssignRole(User(subject), "accountant", Tenants("A", "B"), null)));
            Gained(host, subject, before).Should().Equal(expected);
        }

        // GrantPermission.
        foreach (var subject in new[] { "fresh", "old" })
        {
            var before = Keys(Inspected(host, $"user:{subject}"), withSourceId: false);
            var expected = Keys(IamEffectiveAccess.Evaluate(IamEffectiveAccess.OfGrant(
                new Grant(TenantRead.Descriptor.Id, new Dictionary<string, ScopeConstraint> { ["tenant"] = new ScopeConstraint.Unrestricted() },
                    IamEffectiveAccess.DirectProvenance(Guid.Empty))), registry).Grants, withSourceId: false);
            ShouldSucceed(await host.As(Root, new GrantPermission(User(subject), "invoices.read", AllTenants)));
            Gained(host, subject, before).Should().Equal(expected);
        }

        // UpdateRolePermissions and ApplyRoleTemplateProposal: the assignees of the role, with and without other access.
        ShouldSucceed(await host.As(Root, new CreateRole("clerk", "Clerk", ["invoices.read"])));
        ShouldSucceed(await host.As(Root, new AssignRole(User("c1"), "clerk", Tenants("A"), null)));
        ShouldSucceed(await host.As(Root, new AssignRole(User("c2"), "clerk", Tenants("B"), null)));
        ShouldSucceed(await host.As(Root, new GrantPermission(User("c2"), "invoices.archive", ScopeDto.None)));
        await ChangeRole(host, "clerk", ["c1", "c2"], () => host.As(Root, new UpdateRolePermissions("clerk", ["invoices.read", "invoices.approve"])), ApproveInvoices.Descriptor.Id);

        // The template role "accountant" already has the assignees "new" (no other access) and "old" (a direct grant).
        var proposal = await host.SeedProposal("accountant", "invoices.read", "invoices.approve");
        await ChangeRole(host, "accountant", ["new", "old"], () => host.As(Root, new ApplyRoleTemplateProposal(proposal.ToString())), ApproveInvoices.Descriptor.Id);
    }

    private static async Task ChangeRole(ManagementHost host, string roleId, string[] subjects, Func<Task<Either<Exception, Unit>>> change, PermissionId added)
    {
        var registry = Registry(host);
        var before = subjects.ToDictionary(s => s, s => Keys(Inspected(host, $"user:{s}"), withSourceId: false));
        var candidate = IamEffectiveAccess.Evaluate(
            host.Host.Read(db => IamEffectiveAccess.OfRoleAdditionsAsync(db, roleId, [added], default).GetAwaiter().GetResult()), registry).Grants;
        ShouldSucceed(await change());

        var expected = Keys(candidate, withSourceId: false);
        var gainedAll = subjects.SelectMany(s => Gained(host, s, before[s])).Order(StringComparer.Ordinal).ToList();
        gainedAll.Should().Equal(expected);
    }

    private static List<string> Gained(ManagementHost host, string subject, List<string> before)
    {
        var after = Keys(Inspected(host, $"user:{subject}"), withSourceId: false);
        var remaining = before.ToList();
        var gained = new List<string>();
        foreach (var key in after)
        {
            if (!remaining.Remove(key))
                gained.Add(key);
        }

        return gained.Order(StringComparer.Ordinal).ToList();
    }

    [Fact]
    public async Task E3_EvaluationOfAUnionIsTheUnionOfTheEvaluations()
    {
        const int seed = 20261222;
        var random = new Random(seed);
        await using var host = ManagementHost.Create();
        var registry = Registry(host);
        PermissionId[] read = [TenantRead.Descriptor.Id];
        var roles = new Dictionary<string, PermissionId[]>
        {
            ["accountant"] = read,
            ["clerk"] = [TenantRead.Descriptor.Id, ApproveInvoices.Descriptor.Id],
            ["archivist"] = [Archive.Descriptor.Id]
        };
        string[] tenants = ["A", "B", "C", "D"];

        ScopeConstraint Scope() => random.Next(4) == 0
            ? new ScopeConstraint.Unrestricted()
            : new ScopeConstraint.Values(tenants.Where(_ => random.Next(2) == 0).ToHashSet(StringComparer.Ordinal));

        IEnumerable<AccessSource> Elements(int count, string tag)
        {
            for (var i = 0; i < count; i++)
            {
                if (random.Next(3) == 0)
                {
                    var permission = random.Next(2) == 0 ? TenantRead.Descriptor.Id : ApproveInvoices.Descriptor.Id;
                    yield return IamEffectiveAccess.OfGrant(new Grant(permission, new Dictionary<string, ScopeConstraint> { ["tenant"] = Scope() }, IamEffectiveAccess.DirectProvenance(Guid.NewGuid())));
                    continue;
                }

                var role = roles.Keys.ElementAt(random.Next(roles.Count));
                var scope = new Dictionary<string, ScopeConstraint>();
                var restrictions = new Dictionary<PermissionId, IReadOnlyDictionary<string, ScopeConstraint>>();
                if (role != "archivist")
                {
                    scope["tenant"] = Scope();
                    if (random.Next(2) == 0)
                        restrictions[TenantRead.Descriptor.Id] = new Dictionary<string, ScopeConstraint> { ["tenant"] = Scope() };
                }

                yield return IamEffectiveAccess.OfAssignment(new RoleAssignment($"{tag}{i}", role, scope, restrictions), roles[role]);
            }
        }

        static AccessSource Union(IEnumerable<AccessSource> parts)
        {
            var all = parts.ToList();
            return new AccessSource(
                [.. all.SelectMany(p => p.Roles).GroupBy(r => r.RoleId).Select(g => g.First())],
                [.. all.SelectMany(p => p.Assignments)],
                [.. all.SelectMany(p => p.DirectGrants)],
                null);
        }

        for (var round = 0; round < 200; round++)
        {
            var a = Elements(random.Next(0, 5), "a").ToList();
            var b = Elements(random.Next(0, 5), "b").ToList();
            var whole = Keys(IamEffectiveAccess.Evaluate(Union([.. a, .. b]), registry).Grants);
            var parts = Keys([.. IamEffectiveAccess.Evaluate(Union(a), registry).Grants, .. IamEffectiveAccess.Evaluate(Union(b), registry).Grants]);
            whole.Should().Equal(parts, $"seed {seed}, round {round}");
        }
    }

    [Fact]
    public void E4_OnlyTheEffectiveAccessComponentNormalizesAndComposesAccess()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "NEvo.sln")))
            directory = directory.Parent;
        directory.Should().NotBeNull();

        var sources = Directory.EnumerateFiles(Path.Combine(directory!.FullName, "src", "NEvo.Iam"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
            .ToList();
        sources.Should().NotBeEmpty();

        var offenders = sources
            .Where(f => Path.GetFileName(f) != "IamEffectiveAccess.cs")
            .Where(f =>
            {
                var text = File.ReadAllText(f);
                return text.Contains("GrantNormalizer.Normalize", StringComparison.Ordinal) || text.Contains("new AccessSource(", StringComparison.Ordinal);
            })
            .Select(Path.GetFileName)
            .ToList();
        offenders.Should().BeEmpty();
        File.ReadAllText(sources.Single(f => Path.GetFileName(f) == "IamEffectiveAccess.cs")).Should().Contain("GrantNormalizer.Normalize").And.Contain("new AccessSource(");
    }
}
