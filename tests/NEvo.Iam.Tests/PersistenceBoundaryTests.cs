using System.Data.Common;
using LanguageExt;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using NEvo.Audit;
using NEvo.Audit.EntityFramework;
using NEvo.EntityFramework.Transactions;
using NEvo.Iam.Guards;
using NEvo.Iam.Persistence;
using NEvo.Transactions;

namespace NEvo.Iam.Tests;

public sealed class PersistenceBoundaryTests : IAsyncLifetime
{
    private readonly IamTestHost _host = new();

    public Task InitializeAsync()
    {
        _host.WithMessaging().WithIam().Build();
        return Task.CompletedTask;
    }

    public async Task DisposeAsync() => await _host.DisposeAsync();

    [Fact]
    public async Task IamDbContextIsScopedEnlistedAndTheFactoryCreatesReadOnlyInstances()
    {
        _host.ValidateOnStart();
        await using var scope = _host.Scope();
        var first = scope.ServiceProvider.GetRequiredService<IamDbContext>();
        scope.ServiceProvider.GetRequiredService<IamDbContext>().Should().BeSameAs(first);
        first.EnlistedStoreKey.Should().Be(IamPersistence.StoreKey);
        first.Model.GetDefaultSchema().Should().Be("iam");
        typeof(IamDbContext).GetProperties().Where(p => p.PropertyType.IsGenericType && p.PropertyType.GetGenericTypeDefinition() == typeof(DbSet<>))
            .Should().BeEmpty("IamDbContext exposes no public entity sets");

        await using var other = _host.Scope();
        other.ServiceProvider.GetRequiredService<IamDbContext>().Should().NotBeSameAs(first);

        using var readOnly = scope.ServiceProvider.GetRequiredService<IDbContextFactory<IamDbContext>>().CreateDbContext();
        readOnly.Should().NotBeSameAs(first);
        readOnly.IsReadOnly.Should().BeTrue();
        readOnly.EnlistedStoreKey.Should().BeNull();
    }

    [Fact]
    public async Task IamRegistersNoMiddlewareOfItsOwnAndUsesTheMessageAuditStages150And460()
    {
        await using var scope = _host.Scope();
        scope.ServiceProvider.GetServices<NEvo.Messaging.Handling.MessageProcessingMiddlewareConfig>()
            .Where(c => c.Middleware.GetType().Namespace!.StartsWith("NEvo.Iam", StringComparison.Ordinal))
            .Should().BeEmpty();
        scope.ServiceProvider.GetServices<NEvo.Messaging.Handling.MessageProcessingHandlerMiddlewareConfig>()
            .Where(c => c.Middleware.GetType().Namespace!.StartsWith("NEvo.Iam", StringComparison.Ordinal))
            .Should().BeEmpty();

        scope.ServiceProvider.GetServices<NEvo.Messaging.Handling.MessageProcessingHandlerMiddlewareConfig>()
            .Where(c => c.Middleware.GetType().Namespace == "NEvo.Messaging.Audit")
            .ToDictionary(c => c.Middleware.GetType().Name, c => c.Order)
            .Should().BeEquivalentTo(new Dictionary<string, int> { ["AuditEntryMiddleware"] = 150, ["AuditExecutionMiddleware"] = 460 });

        // The audit stage 460 applies to audited IAM handlers only.
        var registry = scope.ServiceProvider.GetRequiredService<NEvo.Messaging.Handling.IMessageHandlerRegistry>();
        var iamHandler = registry.GetMessageHandler(new Work(_ => TestHandlers.Ok())).Match(h => h, e => throw e);
        var execution = scope.ServiceProvider.GetServices<NEvo.Messaging.Handling.MessageProcessingHandlerMiddlewareConfig>()
            .Single(c => c.Order == 460);
        var context = new Moq.Mock<NEvo.Messaging.Context.IMessageContext>();
        context.SetupGet(c => c.ServiceProvider).Returns(scope.ServiceProvider);
        execution.ShouldApply!((iamHandler, new Work(_ => TestHandlers.Ok()), context.Object)).Should().BeTrue();
        var foreign = new Moq.Mock<NEvo.Messaging.Handling.IMessageHandler>();
        foreign.SetupGet(h => h.HandlerDescription).Returns(new NEvo.Messaging.Handling.MessageHandlerDescription("x", typeof(ForeignWorkHandler), typeof(ForeignWork), null));
        execution.ShouldApply!((foreign.Object, new ForeignWork(), context.Object)).Should().BeFalse();
    }

    [Fact]
    public async Task SecurityManagedSaveOutsideAnOperationThrowsBeforeSql()
    {
        await using var scope = _host.Scope();
        var db = scope.ServiceProvider.GetRequiredService<IamDbContext>();
        db.Add(new TestRole { Id = "outside", Name = "x" });

        var act = () => db.SaveChangesAsync();

        await act.Should().ThrowAsync<AuditOperationRequiredException>();
        _host.Timeline.Events.Should().NotContain(e => e.Contains("Roles"));
        _host.Roles().Should().BeEmpty();
    }

    [Fact]
    public async Task SecurityManagedSaveInsideACoordinatorTransactionButOutsideAnOperationIsRejected()
    {
        await using var scope = _host.Scope();
        var coordinator = scope.ServiceProvider.GetRequiredService<IEfTransactionCoordinator>();
        var result = await coordinator.ExecuteInTransactionAsync(new EfTransactionOptions(StoreKey: IamPersistence.StoreKey), async (_, token) =>
        {
            var db = scope.ServiceProvider.GetRequiredService<IamDbContext>();
            db.Add(new TestRole { Id = "no-scope", Name = "x" });
            await db.SaveChangesAsync(token);
            return Unit.Default;
        });

        result.IsLeft.Should().BeTrue();
        result.IfLeft(e => e.Should().BeOfType<AuditOperationRequiredException>());
        _host.Roles().Should().BeEmpty();
    }

    [Fact]
    public async Task ReadOnlyFactoryInstanceCannotWrite()
    {
        await _host.Seed(new TestRole { Id = "seeded", Name = "x" });
        using var readOnly = _host.Provider.GetRequiredService<IDbContextFactory<IamDbContext>>().CreateDbContext();
        readOnly.Set<TestRole>().Count().Should().Be(1, "reads are allowed");

        readOnly.Add(new TestRole { Id = "written", Name = "x" });
        var save = () => readOnly.SaveChangesAsync();
        await save.Should().ThrowAsync<AuditOperationRequiredException>();

        var delete = () => readOnly.Set<TestRole>().ExecuteDeleteAsync();
        await delete.Should().ThrowAsync<AuditOperationRequiredException>();
        _host.Roles().Select(r => r.Id).Should().Equal("seeded");
    }

    [Fact]
    public async Task BeginOrCommitNotIssuedByTheCoordinatorIsRejected()
    {
        await using var scope = _host.Scope();
        var operations = scope.ServiceProvider.GetRequiredService<IAuditedExecutor>();
        var policy = new TransactionPolicy(StoreKey: IamPersistence.StoreKey);

        // While the coordinator owns the transaction EF itself refuses a second begin (before any interceptor runs).
        var begin = await operations.ExecuteAsync<IServiceProvider, Unit>("test.begin", policy, async (inner, token) =>
        {
            await inner.GetRequiredService<IamDbContext>().Database.BeginTransactionAsync(token);
            return Unit.Default;
        });
        begin.IsLeft.Should().BeTrue();
        begin.IfLeft(e => e.Should().BeAssignableTo<InvalidOperationException>());

        // The NEvo.EntityFramework commit-ownership interceptor rejects a commit the coordinator did not issue.
        var commit = await operations.ExecuteAsync<IServiceProvider, Unit>("test.commit", policy, async (inner, token) =>
        {
            var db = inner.GetRequiredService<IamDbContext>();
            db.Add(new TestRole { Id = "committed-early", Name = "x" });
            inner.GetRequiredService<IAuditLog>().Record(new AuditEvent("test.commit"));
            await db.SaveChangesAsync(token);
            await db.Database.CommitTransactionAsync(token);
            return Unit.Default;
        });
        commit.IsLeft.Should().BeTrue();
        commit.IfLeft(e => e.Should().BeAssignableTo<TransactionGuaranteeException>());

        _host.Roles().Should().BeEmpty();
        _host.Audits().Where(a => a.Outcome == AuditOutcome.Succeeded).Should().BeEmpty();
        _host.Failures().Select(f => f.ReasonCode).Should().BeEquivalentTo(["error", "transaction-guarantee"]);
    }

    [Fact]
    public async Task AuditRecordsAreAppendOnly()
    {
        await _host.Seed();
        await using var scope = _host.Scope();
        var result = await scope.ServiceProvider.GetRequiredService<IAuditedExecutor>().ExecuteAsync<IServiceProvider, Unit>(
            "test.tamper", new TransactionPolicy(StoreKey: IamPersistence.StoreKey), async (inner, token) =>
            {
                var db = inner.GetRequiredService<IamDbContext>();
                var record = await db.Set<AuditRecord>().FirstAsync(token);
                db.Entry(record).Property(r => r.ReasonCode).CurrentValue = "tampered";
                await db.SaveChangesAsync(token);
                return Unit.Default;
            });

        result.IsLeft.Should().BeTrue();
        result.IfLeft(e => e.Should().BeOfType<AuditConfigurationException>());
        _host.Audits().Should().NotContain(a => a.ReasonCode == "tampered");
    }

    [Fact]
    public async Task RawSqlIsRejectedInsideAndOutsideOperations()
    {
        await using var scope = _host.Scope();
        var db = scope.ServiceProvider.GetRequiredService<IamDbContext>();
        var outside = () => db.Database.ExecuteSqlRawAsync("DELETE FROM \"Roles\"");
        await outside.Should().ThrowAsync<AuditConfigurationException>("RejectRawSql is decided before the operation rows (row 3)");

        var inside = await scope.ServiceProvider.GetRequiredService<IAuditedExecutor>().ExecuteAsync<IServiceProvider, Unit>(
            "test.raw", new TransactionPolicy(StoreKey: IamPersistence.StoreKey), async (inner, token) =>
            {
                await inner.GetRequiredService<IamDbContext>().Database.ExecuteSqlRawAsync("DELETE FROM \"Roles\"", token);
                return Unit.Default;
            });
        inside.IsLeft.Should().BeTrue();
        inside.IfLeft(e => e.Should().BeOfType<AuditConfigurationException>());
    }

    [Fact]
    public async Task AuditDetailsAreRedacted()
    {
        await using var scope = _host.Scope();
        var result = await scope.ServiceProvider.GetRequiredService<IAuditedExecutor>().ExecuteAsync<IServiceProvider, Unit>(
            "test.redact", new TransactionPolicy(StoreKey: IamPersistence.StoreKey), (inner, _) =>
            {
                inner.GetRequiredService<IamDbContext>().Add(new TestRole { Id = "r", Name = "x" });
                inner.GetRequiredService<IAuditLog>().Record(new AuditEvent(
                    "test.redact", "role:r",
                    new Dictionary<string, string> { ["password"] = "p@ss", ["ClientSecret"] = "s3cr3t", ["refresh_token"] = "t0k", ["role"] = "r" })
                {
                    Actor = new NEvo.Authorization.Principal(NEvo.Authorization.PrincipalKind.User, "alice")
                });
                return TestHandlers.Ok();
            });

        result.IsRight.Should().BeTrue();
        var record = _host.Audits().Single();
        record.Details!.Should().NotContain("p@ss").And.NotContain("s3cr3t").And.NotContain("t0k");
        record.Details.Should().Contain("\"role\":\"r\"");
        record.Target.Should().Be("role:r");
        record.ActorId.Should().Be("alice");
    }

    [Fact]
    public void AuditLogNeedsAnOpenOperation()
    {
        using var scope = _host.Provider.CreateScope();
        var act = () => scope.ServiceProvider.GetRequiredService<IAuditLog>().Record(new AuditEvent("x"));
        act.Should().Throw<AuditOperationRequiredException>();
    }

    /// <summary>[hyp] EF Core 10 reports ExecuteUpdate/ExecuteDelete through a distinct CommandSource on every execution.</summary>
    [Fact]
    public async Task EfCoreReportsBulkCommandSourcesOnEveryExecutionIncludingCacheHits()
    {
        await _host.Seed(new TestRole { Id = "a", Name = "x" }, new TestRole { Id = "b", Name = "x" });
        var spy = new SourceSpy();
        await using var provider = new ServiceCollection().BuildServiceProvider();
        var options = new DbContextOptionsBuilder<IamDbContext>().UseSqlite(_host.ConnectionString).AddInterceptors(spy)
            .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.CoreEventId.ManyServiceProvidersCreatedWarning));
        ((Microsoft.EntityFrameworkCore.Infrastructure.IDbContextOptionsBuilderInfrastructure)options).AddOrUpdateExtension(
            new IamModelExtension([new TestModelContributor()]));

        for (var i = 0; i < 2; i++)
        {
            await using var db = new IamDbContext(options.Options);
            await db.Set<TestRole>().Where(r => r.Id == "zzz").ExecuteUpdateAsync(s => s.SetProperty(r => r.Name, "y"));
            await db.Set<TestRole>().Where(r => r.Id == "zzz").ExecuteDeleteAsync();
            db.Set<TestRole>().Where(r => r.Id == "zzz").ExecuteUpdate(s => s.SetProperty(r => r.Name, "y"));
            db.Set<TestRole>().Where(r => r.Id == "zzz").ExecuteDelete();
        }

        spy.Sources.Should().Equal(
            CommandSource.ExecuteUpdate, CommandSource.ExecuteDelete, CommandSource.ExecuteUpdate, CommandSource.ExecuteDelete,
            CommandSource.ExecuteUpdate, CommandSource.ExecuteDelete, CommandSource.ExecuteUpdate, CommandSource.ExecuteDelete);
    }

    [Fact]
    public async Task ModelCacheKeyIncludesTheContributorSet()
    {
        await using var extended = new IamTestHost();
        extended.Services.AddSingleton<IIamModelContributor, ExtraModelContributor>();
        extended.WithMessaging().WithIam().Build();

        using var plain = _host.Provider.GetRequiredService<IDbContextFactory<IamDbContext>>().CreateDbContext();
        using var withExtra = extended.Provider.GetRequiredService<IDbContextFactory<IamDbContext>>().CreateDbContext();

        plain.Model.FindEntityType(typeof(TestExtra)).Should().BeNull();
        withExtra.Model.FindEntityType(typeof(TestExtra)).Should().NotBeNull();
        plain.Model.FindEntityType(typeof(AuditRecord)).Should().NotBeNull();
        withExtra.ModelKey.Should().NotBe(plain.ModelKey);

        // Created again after the other host built its model: the cached models stay apart.
        using var plainAgain = _host.Provider.GetRequiredService<IDbContextFactory<IamDbContext>>().CreateDbContext();
        plainAgain.Model.FindEntityType(typeof(TestExtra)).Should().BeNull();
    }

    [Fact]
    public async Task ProtocolOperationPermitsExactlyOneTaggedCommand()
    {
        await _host.Seed(new TestRole { Id = "a", Name = "x" }, new TestRole { Id = "b", Name = "x" }, new TestRole { Id = "c", Name = "x" });
        await using var scope = _host.Scope();
        var db = scope.ServiceProvider.GetRequiredService<IamDbContext>();
        var tag = IamProtocolOperation.TagFor("token-prune", "Roles");

        using (IamProtocolScope.Begin())
        {
            var untagged = () => db.Set<TestRole>().Where(r => r.Id == "a").ExecuteDeleteAsync();
            await untagged.Should().ThrowAsync<AuditOperationRequiredException>("the protocol scope alone permits no bulk DML");

            using (IamProtocolOperation.Begin("token-prune", "Roles"))
            {
                (await db.Set<TestRole>().TagWith(tag).Where(r => r.Id == "a").ExecuteDeleteAsync()).Should().Be(1);
                var second = () => db.Set<TestRole>().TagWith(tag).Where(r => r.Id == "b").ExecuteDeleteAsync();
                await second.Should().ThrowAsync<AuditOperationRequiredException>("a used permit allows no second command");
            }

            using (IamProtocolOperation.Begin("token-revoke", "Roles"))
            {
                var mismatched = () => db.Set<TestRole>().TagWith(tag).Where(r => r.Id == "b").ExecuteDeleteAsync();
                await mismatched.Should().ThrowAsync<AuditOperationRequiredException>("the tag must be the active operation's tag");
            }

            using (IamProtocolOperation.Begin("token-prune", "Roles"))
            {
                // EF Core 10 (SQLite) does not render TagWith for ExecuteUpdate: the untagged command fails closed (decision 90bf2fef).
                var update = () => db.Set<TestRole>().TagWith(tag).Where(r => r.Id == "c").ExecuteUpdateAsync(s => s.SetProperty(r => r.Name, "y"));
                await update.Should().ThrowAsync<AuditOperationRequiredException>();
            }
        }

        var outside = () => db.Set<TestRole>().TagWith(tag).Where(r => r.Id == "b").ExecuteDeleteAsync();
        await outside.Should().ThrowAsync<AuditOperationRequiredException>("outside every scope bulk DML needs an operation");
        _host.Roles().Select(r => (r.Id, r.Name)).Should().Equal(("b", "x"), ("c", "x"));
    }

    [Fact]
    public async Task ProtocolScopeAdmitsOnlyProtocolStateSavesAsAWhole()
    {
        await _host.Seed(new TestRole { Id = "r1", Name = "before" });
        await using var scope = _host.Scope();
        var db = scope.ServiceProvider.GetRequiredService<IamDbContext>();

        // Protocol state outside the protocol scope is an unaudited write: rejected.
        db.Add(new TestToken { Id = Guid.NewGuid(), Value = "outside" });
        var outside = () => db.SaveChangesAsync();
        await outside.Should().ThrowAsync<AuditOperationRequiredException>();
        db.ChangeTracker.Clear();

        using (IamProtocolScope.Begin())
        {
            // A management entity (modified or added) is rejected before SQL, also next to protocol state.
            var role = await db.Set<TestRole>().SingleAsync(r => r.Id == "r1");
            role.Name = "after";
            var modified = () => db.SaveChangesAsync();
            await modified.Should().ThrowAsync<AuditOperationRequiredException>();
            db.ChangeTracker.Clear();

            db.Add(new TestToken { Id = Guid.NewGuid(), Value = "mixed" });
            db.Add(new TestRole { Id = "r2", Name = "x" });
            var mixed = () => db.SaveChangesAsync();
            await mixed.Should().ThrowAsync<AuditOperationRequiredException>("a save is admitted as a whole");
            db.ChangeTracker.Clear();

            // Issuance, redemption and rotation: protocol state only.
            var tokenId = Guid.NewGuid();
            db.Add(new TestToken { Id = tokenId, Value = "issued" });
            await db.SaveChangesAsync();
            (await db.Set<TestToken>().SingleAsync(t => t.Id == tokenId)).Value = "redeemed";
            await db.SaveChangesAsync();
        }

        _host.Roles().Select(r => (r.Id, r.Name)).Should().Equal(("r1", "before"));
        _host.Read(d => d.Set<TestToken>().Select(t => t.Value).ToList()).Should().Equal("redeemed");
        _host.Audits().Should().NotContain(a => a.Outcome != AuditOutcome.Succeeded, "protocol writes outside an operation produce no audit record");
    }

    [Fact]
    public async Task ProtocolExemptionNeverAdmitsAReadOnlyFactoryInstance()
    {
        using var readOnly = _host.Provider.GetRequiredService<IDbContextFactory<IamDbContext>>().CreateDbContext();
        using (IamProtocolScope.Begin())
        {
            readOnly.Add(new TestToken { Id = Guid.NewGuid(), Value = "x" });
            var save = () => readOnly.SaveChangesAsync();
            await save.Should().ThrowAsync<AuditOperationRequiredException>();
            readOnly.ChangeTracker.Clear();

            using (IamProtocolOperation.Begin("token-prune", "Tokens"))
            {
                var tag = IamProtocolOperation.TagFor("token-prune", "Tokens");
                var bulk = () => readOnly.Set<TestToken>().TagWith(tag).ExecuteDeleteAsync();
                await bulk.Should().ThrowAsync<AuditOperationRequiredException>();
            }
        }

        _host.Read(d => d.Set<TestToken>().Count()).Should().Be(0);
    }

    private sealed class SourceSpy : DbCommandInterceptor
    {
        public List<CommandSource> Sources { get; } = [];

        public override InterceptionResult<int> NonQueryExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<int> result)
        {
            Sources.Add(eventData.CommandSource);
            return result;
        }

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            Sources.Add(eventData.CommandSource);
            return new(result);
        }
    }
}
