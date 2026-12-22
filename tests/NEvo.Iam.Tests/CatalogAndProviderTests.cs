using LanguageExt;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NEvo.Audit;
using NEvo.Audit.EntityFramework;
using NEvo.Authorization;
using NEvo.Authorization.Extensibility;
using NEvo.Iam.Management;
using NEvo.Transactions;

namespace NEvo.Iam.Tests;

public sealed class TenantRead : IPermissionDefinition
{
    public static ScopeDimension<string> Tenant { get; } = new("tenant");

    public static PermissionDescriptor Descriptor { get; } = Permission.Define("invoices.read", "Read invoices").InGroup("Invoices").ScopedBy(Tenant);
}

public sealed class Archive : IPermissionDefinition
{
    public static PermissionDescriptor Descriptor { get; } = Permission.Define("invoices.archive", "Archive invoices").InGroup("Invoices");
}

public sealed class ImpostorManageAccess : IPermissionDefinition
{
    public static PermissionDescriptor Descriptor { get; } = Permission.Define("iam.access.manage", "Manage access").InGroup("IAM");
}

public sealed class BusinessDb(DbContextOptions<BusinessDb> options) : DbContext(options)
{
    public DbSet<BusinessRow> Rows => Set<BusinessRow>();
}

public sealed class BusinessRow
{
    public int Id { get; set; }
}

public sealed class CatalogAndProviderTests : IAsyncLifetime
{
    private IamTestHost _host = default!;

    public Task InitializeAsync()
    {
        _host = NewHost(iam => iam.AddRoleTemplate("invoice-clerk", "Invoice clerk", r => r.Grants<TenantRead>()));
        return Task.CompletedTask;
    }

    public async Task DisposeAsync() => await _host.DisposeAsync();

    private static IamTestHost NewHost(Action<IamBuilder>? iam = null)
    {
        var host = new IamTestHost().WithMessaging();
        host.Services.AddNevoAuthorization(a => a.UseNevoIam().AddPermission<TenantRead>().AddPermission<Archive>());
        return host.WithIam(iam).Build();
    }

    private IamCatalogSync Sync => _host.Provider.GetRequiredService<IamCatalogSync>();

    private async Task Write(Action<IamDbContext, IAuditLog> write, string operation = "test.write")
    {
        await using var scope = _host.Scope();
        var result = await scope.ServiceProvider.GetRequiredService<IAuditedExecutor>().ExecuteAsync<IServiceProvider, Unit>(
            operation, new TransactionPolicy(StoreKey: IamPersistence.StoreKey), async (sp, token) =>
            {
                var db = sp.GetRequiredService<IamDbContext>();
                var audit = sp.GetRequiredService<IAuditLog>();
                write(db, audit);
                audit.Record(new AuditEvent(operation));
                await db.SaveChangesAsync(token);
                return Unit.Default;
            });
        result.IsRight.Should().BeTrue(result.Match(_ => "", e => e.ToString()));
    }

    private async Task<Either<Exception, Unit>> TryWrite(Action<IamDbContext, IAuditLog> write)
    {
        await using var scope = _host.Scope();
        return await scope.ServiceProvider.GetRequiredService<IAuditedExecutor>().ExecuteAsync<IServiceProvider, Unit>(
            "test.write", new TransactionPolicy(StoreKey: IamPersistence.StoreKey), async (sp, token) =>
            {
                var db = sp.GetRequiredService<IamDbContext>();
                write(db, sp.GetRequiredService<IAuditLog>());
                await db.SaveChangesAsync(token);
                return Unit.Default;
            });
    }

    private async Task SyncAll()
    {
        (await Sync.SyncCatalogAsync(default)).IsRight.Should().BeTrue();
        (await Sync.ProvisionTemplatesAsync(default)).IsRight.Should().BeTrue();
    }

    private List<T> Rows<T>() where T : class => _host.Read(db => db.Set<T>().AsNoTracking().ToList());

    // ---- catalog (AC7) ----

    [Fact]
    public async Task SyncAddsTheRegistryToTheCatalogAndAuditsEveryChange()
    {
        (await Sync.SyncCatalogAsync(default)).IsRight.Should().BeTrue();

        var catalog = Rows<CatalogPermission>();
        catalog.Select(c => c.PermissionId).Should().BeEquivalentTo(
            "iam.catalog.read", "iam.roles.read", "iam.roles.manage", "iam.access.read", "iam.access.manage", "iam.audit.read", "invoices.read", "invoices.archive");
        catalog.Should().OnlyContain(c => c.Source == "tests" && c.Status == CatalogStatus.Active && c.DescriptorHash.Length == 64);

        var records = _host.Audits().Where(a => a.Operation == IamCatalogSync.CatalogOperation).ToList();
        records.Should().HaveCount(8);
        records.Should().OnlyContain(r => r.Action == "iam.catalog.permission-added" && r.Source == AuditRecordSource.Operation && r.Outcome == AuditOutcome.Succeeded);
        records.Select(r => r.OperationId).Distinct().Should().HaveCount(1, "every change of one sync carries the operation's id");
    }

    [Fact]
    public async Task SyncIsIdempotentAndGrantsNothing()
    {
        await SyncAll();
        var catalog = Rows<CatalogPermission>();
        var audits = _host.Audits().Count;
        var roles = Rows<RoleEntity>();

        await SyncAll();

        _host.Audits().Should().HaveCount(audits, "a second sync changes nothing and writes nothing");
        Rows<CatalogPermission>().Should().BeEquivalentTo(catalog);
        Rows<RoleEntity>().Should().BeEquivalentTo(roles);
        Rows<RoleAssignmentEntity>().Should().BeEmpty();
        Rows<DirectGrantEntity>().Should().BeEmpty();
        Rows<BootstrapRunEntity>().Should().BeEmpty();
    }

    [Fact]
    public async Task AbsentPermissionsOfTheOwnSourceAreMissingAndOtherSourcesAreUntouched()
    {
        await SyncAll();
        var now = DateTimeOffset.UtcNow;
        await Write((db, _) =>
        {
            db.Add(new CatalogPermission { Source = "tests", PermissionId = "old.removed", DisplayName = "Old", DescriptorHash = "h", Status = CatalogStatus.Active, FirstSeenAt = now, UpdatedAt = now });
            db.Add(new CatalogPermission { Source = "other-app", PermissionId = "other.thing", DisplayName = "Other", DescriptorHash = "h", Status = CatalogStatus.Active, FirstSeenAt = now, UpdatedAt = now });
            db.Add(new CatalogPermission { Source = "other-app", PermissionId = "invoices.read", DisplayName = "Foreign", DescriptorHash = "x", Status = CatalogStatus.Active, FirstSeenAt = now, UpdatedAt = now });
        });

        (await Sync.SyncCatalogAsync(default)).IsRight.Should().BeTrue();

        var catalog = Rows<CatalogPermission>();
        catalog.Single(c => c.Source == "tests" && c.PermissionId == "old.removed").Status.Should().Be(CatalogStatus.Missing, "never deleted");
        catalog.Where(c => c.Source == "other-app").Should().OnlyContain(c => c.Status == CatalogStatus.Active);
        catalog.Single(c => c.Source == "other-app" && c.PermissionId == "invoices.read").DisplayName.Should().Be("Foreign");
        _host.Audits().Should().ContainSingle(a => a.Action == "iam.catalog.permission-missing" && a.Target == "old.removed");

        // The permission comes back: restored, audited.
        await Write((db, _) => db.Set<CatalogPermission>().Single(c => c.Source == "tests" && c.PermissionId == "invoices.read").DescriptorHash = "stale");
        (await Sync.SyncCatalogAsync(default)).IsRight.Should().BeTrue();
        _host.Audits().Should().ContainSingle(a => a.Action == "iam.catalog.permission-updated" && a.Target == "invoices.read");
    }

    // ---- templates, system role ----

    [Fact]
    public async Task TemplateCreatesItsRoleOnceAndAChangedTemplateOnlyProposes()
    {
        await SyncAll();

        var role = Rows<RoleEntity>().Single(r => r.RoleId == "invoice-clerk");
        role.TemplateId.Should().Be("invoice-clerk");
        role.IsSystem.Should().BeFalse();
        Rows<RolePermission>().Where(p => p.RoleId == "invoice-clerk").Select(p => p.PermissionId).Should().Equal("invoices.read");
        _host.Audits().Should().ContainSingle(a => a.Action == "iam.role.created-from-template" && a.Target == "invoice-clerk");

        // The stored role came from another definition of the template: sync proposes, never edits.
        await Write((db, _) =>
        {
            db.Set<RoleEntity>().Single(r => r.RoleId == "invoice-clerk").TemplateHash = "older";
            db.Add(new RolePermission { RoleId = "invoice-clerk", PermissionId = "invoices.archive" });
        });
        await SyncAll();
        await SyncAll();

        var proposal = Rows<RoleTemplateProposal>().Should().ContainSingle(p => p.TemplateId == "invoice-clerk").Subject;
        proposal.Status.Should().Be(ProposalStatus.Pending);
        proposal.RoleId.Should().Be("invoice-clerk");
        Rows<RolePermission>().Where(p => p.RoleId == "invoice-clerk").Select(p => p.PermissionId)
            .Should().BeEquivalentTo("invoices.read", "invoices.archive");
        Rows<RoleEntity>().Single(r => r.RoleId == "invoice-clerk").TemplateHash.Should().Be("older");
        _host.Audits().Where(a => a.Action == "iam.role-template.proposal-created").Should().HaveCount(1);
    }

    [Fact]
    public async Task ARoleThatAlreadyHasTheTemplateIdIsNeverOverwrittenByTheTemplate()
    {
        var now = DateTimeOffset.UtcNow;
        await Write((db, audit) =>
        {
            db.Add(new RoleEntity { RoleId = "invoice-clerk", DisplayName = "Mine", CreatedAt = now, UpdatedAt = now });
            audit.Record(new AuditEvent("test.create-role"));
        });

        await SyncAll();

        var role = Rows<RoleEntity>().Single(r => r.RoleId == "invoice-clerk");
        role.DisplayName.Should().Be("Mine");
        role.TemplateId.Should().BeNull();
        Rows<RolePermission>().Should().NotContain(p => p.RoleId == "invoice-clerk");
        Rows<RoleTemplateProposal>().Should().BeEmpty();
    }

    [Fact]
    public async Task IamAdministratorIsProvisionedWithOnlyTheManagementPermissions()
    {
        // The startup service runs before any later hosted service and provisions the system role.
        var hosted = _host.Provider.GetServices<IHostedService>().ToList();
        hosted.IndexOf(Sync).Should().BeGreaterThanOrEqualTo(0);
        await Sync.StartAsync(default);

        var admin = Rows<RoleEntity>().Single(r => r.RoleId == "iam-administrator");
        admin.IsSystem.Should().BeTrue();
        admin.TemplateId.Should().Be("iam-administrator");
        Rows<RolePermission>().Where(p => p.RoleId == "iam-administrator").Select(p => p.PermissionId).Should().BeEquivalentTo(
            "iam.catalog.read", "iam.roles.read", "iam.roles.manage", "iam.access.read", "iam.access.manage", "iam.audit.read");
        _host.Provider.GetRequiredService<IamDefinitions>().IsManagementPermission(PermissionId.Parse("iam.access.manage")).Should().BeTrue();
        _host.Provider.GetRequiredService<IamDefinitions>().IsManagementPermission(PermissionId.Parse("invoices.read")).Should().BeFalse();

        var before = _host.Audits().Count;
        await Sync.StartAsync(default); // a restart changes nothing
        _host.Audits().Should().HaveCount(before);
        Rows<RoleTemplateProposal>().Should().BeEmpty();
    }

    [Fact]
    public async Task ChangedAdministratorDefinitionBecomesAProposalAndTheRoleIsNotDeletable()
    {
        await SyncAll();
        await Write((db, _) => db.Set<RoleEntity>().Single(r => r.RoleId == "iam-administrator").TemplateHash = "older");

        await SyncAll();

        Rows<RoleTemplateProposal>().Should().ContainSingle(p => p.TemplateId == "iam-administrator");
        Rows<RolePermission>().Count(p => p.RoleId == "iam-administrator").Should().Be(6);

        var deleted = await TryWrite((db, audit) =>
        {
            db.Remove(db.Set<RoleEntity>().Single(r => r.RoleId == "iam-administrator"));
            audit.Record(new AuditEvent("test.delete"));
        });
        deleted.IsLeft.Should().BeTrue();
        deleted.IfLeft(e => e.Should().BeOfType<IamSystemRoleException>());
        Rows<RoleEntity>().Should().Contain(r => r.RoleId == "iam-administrator");

        var demoted = await TryWrite((db, audit) =>
        {
            db.Set<RoleEntity>().Single(r => r.RoleId == "iam-administrator").IsSystem = false;
            audit.Record(new AuditEvent("test.demote"));
        });
        demoted.IsLeft.Should().BeTrue();
        Rows<RoleEntity>().Single(r => r.RoleId == "iam-administrator").IsSystem.Should().BeTrue();
    }

    // ---- review findings ----

    [Fact]
    public async Task AFailedCatalogOperationStopsStartupBeforeProvisioningWithoutARetry()
    {
        _host.Faults.FailAuditInserts();

        var start = () => Sync.StartAsync(default);

        await start.Should().ThrowAsync<InvalidOperationException>().WithMessage($"*{IamCatalogSync.CatalogOperation}*");
        Rows<CatalogPermission>().Should().BeEmpty();
        Rows<RoleEntity>().Should().BeEmpty("provisioning does not run after a failed catalog step");
        _host.Audits().Should().ContainSingle("the operation ran once").Which.Operation.Should().Be(IamCatalogSync.CatalogOperation);
    }

    [Fact]
    public void ApplicationAndScopedPermissionsCannotBecomeManagementPermissions()
    {
        var application = () => NewHost(iam => iam.AddManagementPermission<Archive>());
        var scoped = () => NewHost(iam => iam.AddManagementPermission<TenantRead>());

        application.Should().Throw<ArgumentException>().WithMessage("*not an IAM assembly*");
        scoped.Should().Throw<ArgumentException>().WithMessage("*unscoped*");
        _host.Provider.GetRequiredService<IamDefinitions>().ManagementPermissions.Should().HaveCount(6);
    }

    [Fact]
    public async Task APermissionDefinedByTheApplicationUnderAManagementIdStopsStartup()
    {
        await using var host = new IamTestHost().WithMessaging();
        host.Services.AddNevoAuthorization(a => a
            .AddPermission<ReadCatalog>().AddPermission<ReadRoles>().AddPermission<ManageRoles>().AddPermission<ReadAccess>()
            .AddPermission<ImpostorManageAccess>().AddPermission<ReadAudit>()
            .UseAccessProvider<IamAccessProvider>());
        host.WithIam().Build();

        var start = () => host.Provider.GetRequiredService<IamCatalogSync>().StartAsync(default);

        await start.Should().ThrowAsync<AuthorizationConfigurationException>().WithMessage("*iam.access.manage*");
        host.Read(db => db.Set<RoleEntity>().ToList()).Should().BeEmpty();
    }

    [Theory]
    [InlineData("delete")]
    [InlineData("demote")]
    [InlineData("detach-from-template")]
    public async Task ADetachedStubCannotDeleteOrDemoteTheSystemRole(string attack)
    {
        await SyncAll();
        var now = DateTimeOffset.UtcNow;

        var result = await TryWrite((db, audit) =>
        {
            if (attack == "delete")
                db.Remove(new RoleEntity { RoleId = "iam-administrator" });
            else
                db.Update(new RoleEntity
                {
                    RoleId = "iam-administrator", DisplayName = "x", CreatedAt = now, UpdatedAt = now,
                    IsSystem = attack != "demote", TemplateId = attack == "demote" ? "iam-administrator" : null
                });
            audit.Record(new AuditEvent("test.attack"));
        });

        result.IsLeft.Should().BeTrue();
        result.IfLeft(e => e.Should().BeOfType<IamSystemRoleException>());
        var role = Rows<RoleEntity>().Single(r => r.RoleId == "iam-administrator");
        role.IsSystem.Should().BeTrue();
        role.TemplateId.Should().Be("iam-administrator");
        Rows<RolePermission>().Count(p => p.RoleId == "iam-administrator").Should().Be(6);
    }

    // ---- persistence ----

    [Fact]
    public async Task ManagementEntityOutsideAnAuditedOperationIsRejectedBeforeSql()
    {
        await using var scope = _host.Scope();
        var db = scope.ServiceProvider.GetRequiredService<IamDbContext>();
        db.Add(new RoleEntity { RoleId = "sneaky", DisplayName = "x", CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow });
        _host.Timeline.Clear();

        var act = () => db.SaveChangesAsync();

        await act.Should().ThrowAsync<AuditOperationRequiredException>();
        _host.Timeline.Events.Should().BeEmpty("rejected before SQL");
        Rows<RoleEntity>().Should().BeEmpty();
    }

    [Fact]
    public void AuditRecordsAreMappedInSchemaIamAndSubjectPairsAreNonUniqueIndexes()
    {
        using var db = _host.Provider.GetRequiredService<IDbContextFactory<IamDbContext>>().CreateDbContext();
        db.Model.FindEntityType(typeof(AuditRecord))!.GetSchema().Should().Be("iam");

        foreach (var type in new[] { typeof(RoleAssignmentEntity), typeof(DirectGrantEntity), typeof(BootstrapRunEntity) })
        {
            var entity = db.Model.FindEntityType(type)!;
            entity.GetSchema().Should().Be("iam");
            var pair = entity.GetIndexes().Single(i => i.Properties.Select(p => p.Name).SequenceEqual(["SubjectKind", "SubjectId"]));
            pair.IsUnique.Should().BeFalse();
            entity.FindPrimaryKey()!.Properties.Select(p => p.Name).Should().NotContain("SubjectKind").And.NotContain("SubjectId");
        }
    }

    // ---- provider (DEC-15) ----

    private async Task<IReadOnlyList<Grant>> Effective(PrincipalKind kind, string id)
    {
        await using var scope = _host.Scope();
        var provider = scope.ServiceProvider.GetRequiredService<IAccessProvider>();
        var source = await provider.ResolveAsync(new AccessRequest(ExecutionIdentity.For(new Principal(kind, id))), default);
        source.IsRight.Should().BeTrue(source.Match(_ => "", e => e.ToString()));
        return GrantNormalizer.Normalize(source.RightToSeq().Single(), scope.ServiceProvider.GetRequiredService<IPermissionRegistry>()).Grants;
    }

    private static string Tenants(Grant grant)
        => string.Join(",", ((ScopeConstraint.Values)grant.Constraints["tenant"]).Items.Order(StringComparer.Ordinal));

    [Fact]
    public void ProviderHasGrantsAndSubjectResolution()
        => _host.Provider.CreateScope().ServiceProvider.GetRequiredService<IAccessProvider>().Capabilities
            .Should().Be(AccessProviderCapabilities.Grants | AccessProviderCapabilities.SubjectResolution);

    [Fact]
    public async Task OneSubjectResolvesSeveralAssignmentsAndDirectGrantsAndKindsAreIsolated()
    {
        await SyncAll();
        var now = DateTimeOffset.UtcNow;
        ScopeConstraint Values(params string[] v) => new ScopeConstraint.Values(v.ToHashSet());

        await Write((db, audit) =>
        {
            foreach (var (kind, tenant) in new[] { ("user", "t1"), ("user", "t2"), ("service", "t9") })
            {
                db.Add(new RoleAssignmentEntity
                {
                    AssignmentId = Guid.NewGuid(),
                    SubjectKind = kind,
                    SubjectId = "x",
                    RoleId = "invoice-clerk",
                    Scope = Management.ScopeJson.Serialize(new Dictionary<string, ScopeConstraint> { ["tenant"] = Values(tenant) }),
                    CreatedAt = now
                });
            }

            db.Add(new DirectGrantEntity
            {
                GrantId = Guid.NewGuid(), SubjectKind = "user", SubjectId = "x", PermissionId = "invoices.read", CreatedAt = now,
                Constraints = Management.ScopeJson.Serialize(new Dictionary<string, ScopeConstraint> { ["tenant"] = Values("t3") })
            });
            db.Add(new DirectGrantEntity
            {
                GrantId = Guid.NewGuid(), SubjectKind = "user", SubjectId = "x", PermissionId = "invoices.archive", CreatedAt = now
            });
            audit.Record(new AuditEvent("test.assign"));
        });

        var user = await Effective(PrincipalKind.User, "x");
        // two scoped assignments of a role with one permission, plus two direct grants; they coexist and stay separate (DEC-15)
        user.Should().HaveCount(2 + 2);
        user.Where(g => g.Permission.Value == "invoices.read").Select(Tenants).Should().BeEquivalentTo("t1", "t2", "t3");
        user.Where(g => g.Permission.Value == "invoices.read" && g.Provenance!.Source == "direct-grant").Should().ContainSingle();
        user.Where(g => g.Permission.Value == "invoices.archive").Should().ContainSingle("the unscoped direct grant only; the scoped assignments do not apply to an unscoped permission");
        user.Where(g => g.Provenance!.Source == "role-assignment").Should().OnlyContain(g => g.Provenance!.RoleId == "invoice-clerk" && g.Provenance.AssignmentId != null);

        var service = await Effective(PrincipalKind.Service, "x");
        service.Should().HaveCount(1, "only the service's own assignment resolves; user:x grants never leak");
        Tenants(service.Single()).Should().Be("t9");

        (await Effective(PrincipalKind.System, "x")).Should().BeEmpty();
        (await Effective(PrincipalKind.User, "nobody")).Should().BeEmpty();
    }

    [Fact]
    public async Task StoreFailureIsALeftNeverAnEmptyRight()
    {
        await using var scope = _host.Scope();
        var provider = scope.ServiceProvider.GetRequiredService<IAccessProvider>();

        // A host whose database is gone.
        await using var broken = new IamTestHost().WithMessaging();
        broken.Services.AddNevoAuthorization(a => a.UseNevoIam());
        broken.WithIam().Build();
        using (var db = broken.Provider.GetRequiredService<IDbContextFactory<IamDbContext>>().CreateDbContext())
            db.Database.EnsureDeleted();
        await using var brokenScope = broken.Scope(); // the tables do not exist

        var result = await brokenScope.ServiceProvider.GetRequiredService<IAccessProvider>()
            .ResolveAsync(new AccessRequest(ExecutionIdentity.For(new Principal(PrincipalKind.User, "x"))), default);

        result.IsLeft.Should().BeTrue();
        (await provider.ResolveAsync(new AccessRequest(ExecutionIdentity.For(new Principal(PrincipalKind.User, "x"))), default)).IsRight.Should().BeTrue();
    }

    [Fact]
    public async Task ResolutionInsideATransactionOnAnotherStoreDoesNotEnlistTheIamStore()
    {
        var path = Path.Combine(Path.GetTempPath(), $"nevo-biz-{Guid.NewGuid():N}.db");
        try
        {
            await using var host = new IamTestHost().WithMessaging();
            host.Services.AddDbContext<BusinessDb>(o => o.UseSqlite($"Data Source={path};Pooling=False").ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.CoreEventId.ManyServiceProvidersCreatedWarning)));
            host.Services.AddEntityFrameworkTransactions(b => b.AddDbContext<BusinessDb>("business"));
            host.Services.AddNevoAuthorization(a => a.UseNevoIam().AddPermission<TenantRead>());
            host.WithIam().Build();
            using (var business = host.Provider.GetRequiredService<IServiceScopeFactory>().CreateScope())
                business.ServiceProvider.GetRequiredService<BusinessDb>().Database.EnsureCreated();

            await using var scope = host.Scope();
            var executor = scope.ServiceProvider.GetRequiredService<ITransactionalExecutor>();
            var result = await executor.ExecuteAsync<IServiceProvider, int>(
                new TransactionPolicy(StoreKey: "business"), async (sp, token) =>
                {
                    sp.GetRequiredService<BusinessDb>().Rows.Add(new BusinessRow());
                    await sp.GetRequiredService<BusinessDb>().SaveChangesAsync(token);
                    var coordinator = sp.GetRequiredService<NEvo.EntityFramework.Transactions.IEfTransactionCoordinator>();
                    var access = await sp.GetRequiredService<IAccessProvider>()
                        .ResolveAsync(new AccessRequest(ExecutionIdentity.For(new Principal(PrincipalKind.User, "x"))), token);
                    access.IsRight.Should().BeTrue();
                    coordinator.CurrentTransaction.Should().NotBeNull();
                    return 1;
                });

            result.IsRight.Should().BeTrue(result.Match(_ => "", e => e.ToString()));
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            try { File.Delete(path); } catch (IOException) { }
        }
    }

    [Fact]
    public async Task UseNevoIamRegistersTheSixPermissionsAndTheProvider()
    {
        var registry = _host.Provider.GetRequiredService<IPermissionRegistry>();
        registry.All.Select(p => p.Id.Value).Where(i => i.StartsWith("iam.", StringComparison.Ordinal)).Should().BeEquivalentTo(
            "iam.catalog.read", "iam.roles.read", "iam.roles.manage", "iam.access.read", "iam.access.manage", "iam.audit.read");
        registry.All.Where(p => p.Id.Value.StartsWith("iam.", StringComparison.Ordinal)).Should().OnlyContain(p => !p.IsScoped);
        await using var scope = _host.Scope();
        scope.ServiceProvider.GetRequiredService<IAccessProvider>().Should().BeOfType<IamAccessProvider>();
    }
}
