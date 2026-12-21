using System.Data.Common;
using LanguageExt;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using NEvo.EntityFramework.Transactions;
using NEvo.Iam.Guards;
using NEvo.Iam.Persistence;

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
    public async Task IamMiddlewaresRunAtTheirStagesAndHandlerStagesApplyOnlyToIamHandlers()
    {
        await using var scope = _host.Scope();
        var message = scope.ServiceProvider.GetServices<NEvo.Messaging.Handling.MessageProcessingMiddlewareConfig>()
            .Where(c => c.Middleware.GetType().Namespace == "NEvo.Iam.Operations")
            .ToDictionary(c => c.Middleware.GetType().Name, c => c.Order);
        message.Should().BeEquivalentTo(new Dictionary<string, int>
        {
            ["IamOperationOutcomeMiddleware"] = 350,
            ["IamAttemptMiddleware"] = 410,
            ["IamAttemptTransactionMiddleware"] = 510
        });

        var handler = scope.ServiceProvider.GetServices<NEvo.Messaging.Handling.MessageProcessingHandlerMiddlewareConfig>()
            .Where(c => c.Middleware.GetType().Namespace == "NEvo.Iam.Operations")
            .ToArray();
        handler.ToDictionary(c => c.Middleware.GetType().Name, c => c.Order).Should().BeEquivalentTo(new Dictionary<string, int>
        {
            ["IamOperationEntryMiddleware"] = 150,
            ["IamOperationExecutionMiddleware"] = 460
        });

        var registry = scope.ServiceProvider.GetRequiredService<NEvo.Messaging.Handling.IMessageHandlerRegistry>();
        var iamHandler = registry.GetMessageHandler(new Work(_ => TestHandlers.Ok())).Match(h => h, e => throw e);
        foreach (var config in handler)
        {
            config.ShouldApply!((iamHandler, new Work(_ => TestHandlers.Ok()), null!)).Should().BeTrue();
            var foreign = new Moq.Mock<NEvo.Messaging.Handling.IMessageHandler>();
            foreign.SetupGet(h => h.HandlerDescription).Returns(new NEvo.Messaging.Handling.MessageHandlerDescription("x", typeof(ForeignWorkHandler), typeof(ForeignWork), null));
            config.ShouldApply!((foreign.Object, new ForeignWork(), null!)).Should().BeFalse();
        }
    }

    [Fact]
    public async Task SecurityManagedSaveOutsideAnOperationThrowsBeforeSql()
    {
        await using var scope = _host.Scope();
        var db = scope.ServiceProvider.GetRequiredService<IamDbContext>();
        db.Add(new TestRole { Id = "outside", Name = "x" });

        var act = () => db.SaveChangesAsync();

        await act.Should().ThrowAsync<IamTransactionRequiredException>();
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
        result.IfLeft(e => e.Should().BeOfType<IamTransactionRequiredException>());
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
        await save.Should().ThrowAsync<IamTransactionRequiredException>();

        var delete = () => readOnly.Set<TestRole>().ExecuteDeleteAsync();
        await delete.Should().ThrowAsync<IamTransactionRequiredException>();
        _host.Roles().Select(r => r.Id).Should().Equal("seeded");
    }

    [Fact]
    public async Task BeginOrCommitNotIssuedByTheCoordinatorIsRejected()
    {
        await using var scope = _host.Scope();
        var operations = scope.ServiceProvider.GetRequiredService<IIamOperations>();

        // While the coordinator owns the transaction EF itself refuses a second begin (before any interceptor runs).
        var begin = await operations.RunAsync<Unit>("test.begin", async (_, token) =>
        {
            var db = scope.ServiceProvider.GetRequiredService<IamDbContext>();
            await db.Database.BeginTransactionAsync(token);
            return Unit.Default;
        }, default);
        begin.IsLeft.Should().BeTrue();
        begin.IfLeft(e => e.Should().BeAssignableTo<InvalidOperationException>());

        // Inside an operation without a coordinator transaction, the guard rejects a store-initiated begin.
        var loose = await _host.Dispatch(new LooseWork(async s =>
        {
            await s.Db.Database.BeginTransactionAsync(s.Token);
            return Unit.Default;
        }));
        loose.IsLeft.Should().BeTrue();
        loose.IfLeft(e => e.Should().BeOfType<IamTransactionGuaranteeException>());

        var commit = await operations.RunAsync<Unit>("test.commit", async (_, token) =>
        {
            var db = scope.ServiceProvider.GetRequiredService<IamDbContext>();
            db.Add(new TestRole { Id = "committed-early", Name = "x" });
            scope.ServiceProvider.GetRequiredService<IIamAuditWriter>().Record(new IamAuditRecord("test.commit", IamAuditOutcome.Succeeded, null, null, null, null));
            await db.SaveChangesAsync(token);
            await db.Database.CommitTransactionAsync(token);
            return Unit.Default;
        }, default);
        commit.IsLeft.Should().BeTrue();
        commit.IfLeft(e => e.Should().BeOfType<IamTransactionGuaranteeException>());

        _host.Roles().Should().BeEmpty();
        _host.Audits().Where(a => a.Outcome == IamAuditOutcome.Succeeded).Should().BeEmpty();
        _host.Failures().Select(f => f.ReasonCode).Should().BeEquivalentTo(["error", "transaction-guarantee", "transaction-guarantee"]);
    }

    [Fact]
    public async Task AuditRecordsAreAppendOnly()
    {
        await _host.Seed();
        await using var scope = _host.Scope();
        var result = await scope.ServiceProvider.GetRequiredService<IIamOperations>().RunAsync<Unit>("test.tamper", async (_, token) =>
        {
            var db = scope.ServiceProvider.GetRequiredService<IamDbContext>();
            var record = await db.Set<IamAuditRecordEntity>().FirstAsync(token);
            record.ReasonCode = "tampered";
            await db.SaveChangesAsync(token);
            return Unit.Default;
        }, default);

        result.IsLeft.Should().BeTrue();
        result.IfLeft(e => e.Should().BeOfType<IamTransactionGuaranteeException>());
        _host.Audits().Should().NotContain(a => a.ReasonCode == "tampered");
    }

    [Fact]
    public async Task RawSqlIsRejectedInsideAndOutsideOperations()
    {
        await using var scope = _host.Scope();
        var db = scope.ServiceProvider.GetRequiredService<IamDbContext>();
        var outside = () => db.Database.ExecuteSqlRawAsync("DELETE FROM \"Roles\"");
        await outside.Should().ThrowAsync<IamTransactionRequiredException>();

        var inside = await scope.ServiceProvider.GetRequiredService<IIamOperations>().RunAsync<Unit>("test.raw", async (_, token) =>
        {
            await db.Database.ExecuteSqlRawAsync("DELETE FROM \"Roles\"", token);
            return Unit.Default;
        }, default);
        inside.IsLeft.Should().BeTrue();
        inside.IfLeft(e => e.Should().BeOfType<IamTransactionGuaranteeException>());
    }

    [Fact]
    public async Task AuditDetailsAreRedacted()
    {
        await using var scope = _host.Scope();
        var result = await scope.ServiceProvider.GetRequiredService<IIamOperations>().RunAsync<Unit>("test.redact", (_, _) =>
        {
            scope.ServiceProvider.GetRequiredService<IamDbContext>().Add(new TestRole { Id = "r", Name = "x" });
            scope.ServiceProvider.GetRequiredService<IIamAuditWriter>().Record(new IamAuditRecord(
                "test.redact", IamAuditOutcome.Succeeded, new SubjectRef("user", "alice"), "role:r", null,
                new Dictionary<string, string> { ["password"] = "p@ss", ["ClientSecret"] = "s3cr3t", ["refresh_token"] = "t0k", ["role"] = "r" }));
            return TestHandlers.Ok();
        }, default);

        result.IsRight.Should().BeTrue();
        var details = _host.Audits().Single().Details!;
        details.Should().NotContain("p@ss").And.NotContain("s3cr3t").And.NotContain("t0k");
        details.Should().Contain("\"role\":\"r\"");
    }

    [Fact]
    public void AuditWriterNeedsAnOpenOperation()
    {
        using var scope = _host.Provider.CreateScope();
        var act = () => scope.ServiceProvider.GetRequiredService<IIamAuditWriter>()
            .Record(new IamAuditRecord("x", IamAuditOutcome.Succeeded, null, null, null, null));
        act.Should().Throw<IamTransactionRequiredException>();
    }

    /// <summary>[hyp] EF Core 10 reports ExecuteUpdate/ExecuteDelete through a distinct CommandSource on every execution.</summary>
    [Fact]
    public async Task EfCoreReportsBulkCommandSourcesOnEveryExecutionIncludingCacheHits()
    {
        await _host.Seed(new TestRole { Id = "a", Name = "x" }, new TestRole { Id = "b", Name = "x" });
        var spy = new SourceSpy();
        await using var provider = new ServiceCollection().BuildServiceProvider();
        var options = new DbContextOptionsBuilder<IamDbContext>().UseSqlite(_host.ConnectionString).AddInterceptors(spy);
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
        plain.Model.FindEntityType(typeof(IamAuditRecordEntity)).Should().NotBeNull();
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
            await untagged.Should().ThrowAsync<IamTransactionGuaranteeException>("the protocol scope alone permits no bulk DML");

            using (IamProtocolOperation.Begin("token-prune", "Roles"))
            {
                (await db.Set<TestRole>().TagWith(tag).Where(r => r.Id == "a").ExecuteDeleteAsync()).Should().Be(1);
                var second = () => db.Set<TestRole>().TagWith(tag).Where(r => r.Id == "b").ExecuteDeleteAsync();
                await second.Should().ThrowAsync<IamTransactionGuaranteeException>("a used permit allows no second command");
            }

            using (IamProtocolOperation.Begin("token-revoke", "Roles"))
            {
                var mismatched = () => db.Set<TestRole>().TagWith(tag).Where(r => r.Id == "b").ExecuteDeleteAsync();
                await mismatched.Should().ThrowAsync<IamTransactionGuaranteeException>("the tag must be the active operation's tag");
            }

            using (IamProtocolOperation.Begin("token-prune", "Roles"))
            {
                // EF Core 10 (SQLite) does not render TagWith for ExecuteUpdate: the untagged command fails closed.
                var update = () => db.Set<TestRole>().TagWith(tag).Where(r => r.Id == "c").ExecuteUpdateAsync(s => s.SetProperty(r => r.Name, "y"));
                await update.Should().ThrowAsync<IamTransactionGuaranteeException>();
            }
        }

        var outside = () => db.Set<TestRole>().TagWith(tag).Where(r => r.Id == "b").ExecuteDeleteAsync();
        await outside.Should().ThrowAsync<IamTransactionRequiredException>("outside every scope bulk DML needs an operation");
        _host.Roles().Select(r => (r.Id, r.Name)).Should().Equal(("b", "x"), ("c", "x"));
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
