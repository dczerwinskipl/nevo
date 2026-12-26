using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NEvo.Transactions;

namespace NEvo.Audit.EntityFramework.Tests;

/// <summary>A2, A4, A5: success records atomic with the change, failure records after the rollback, store separation.</summary>
public sealed class OperationRecordTests
{
    private static Task<Either<Exception, Unit>> Done() => Task.FromResult<Either<Exception, Unit>>(Unit.Default);

    [Fact]
    public async Task A2_DirectExecutor_SuccessRecordIsAtomicWithTheChange()
    {
        await using var host = new ConfigHost().WithAudit(log => log.RequireAuditedOperation()).Build();
        await using var scope = host.Scope();
        var executor = scope.ServiceProvider.GetRequiredService<IAuditedExecutor>();

        var result = await executor.ExecuteAsync<IServiceProvider, Unit>("config.set", (sp, _) =>
        {
            sp.GetRequiredService<ConfigDbContext>().Settings.Add(new Setting { Name = "ui.theme", Value = "dark" });
            sp.GetRequiredService<IAuditLog>().Record(new AuditEvent("setting.set", "ui.theme"));
            return Done();
        });

        result.Should().BeRight();
        host.Settings().Should().ContainSingle();
        var audit = host.Audits().Should().ContainSingle().Subject;
        audit.Operation.Should().Be("config.set");
        audit.Action.Should().Be("setting.set");
        audit.Outcome.Should().Be(AuditOutcome.Succeeded);
        audit.Source.Should().Be(AuditRecordSource.Operation);
        audit.ApplicationContext.Should().Be("tests");
        audit.ParentOperationId.Should().BeNull();
    }

    [Fact]
    public async Task A2_Closure_RollbackLeavesNoSuccessRecordAndWritesOneFailedRecordAfterTheRollback()
    {
        await using var host = new ConfigHost().WithAudit(log => log.RequireAuditedOperation()).Build();
        await using var scope = host.Scope();
        var executor = scope.ServiceProvider.GetRequiredService<IAuditedExecutor>();
        var db = scope.ServiceProvider.GetRequiredService<ConfigDbContext>();
        var audit = scope.ServiceProvider.GetRequiredService<IAuditLog>();
        Guid operationId = default;

        var result = await executor.ExecuteAsync("config.fail", async token =>
        {
            db.Settings.Add(new Setting { Name = "x", Value = "1" });
            audit.Record(new AuditEvent("setting.set", "x"));
            await db.SaveChangesAsync(token);
            operationId = audit.Current.Match(c => c.OperationId, () => Guid.Empty);
            return Left<Exception, Unit>(new InvalidOperationException("boom"));
        });

        result.Should().BeLeft();
        host.Settings().Should().BeEmpty();
        var failure = host.Audits().Should().ContainSingle().Subject;
        failure.Outcome.Should().Be(AuditOutcome.Failed);
        failure.Source.Should().Be(AuditRecordSource.FinalOutcome);
        failure.OperationId.Should().Be(operationId);
        failure.Operation.Should().Be("config.fail");
        failure.ReasonCode.Should().Be("error");
        failure.Details.Should().Contain("InvalidOperationException").And.NotContain("boom");
    }

    [Fact]
    public async Task A2_RequiresNewChild_HasItsOwnOperationIdAndTheParentId()
    {
        await using var host = new ConfigHost().WithAudit(log => log.RequireAuditedOperation()).Build();
        await using var scope = host.Scope();
        var executor = scope.ServiceProvider.GetRequiredService<IAuditedExecutor>();
        Guid parentId = default;

        var result = await executor.ExecuteAsync<IServiceProvider, Unit>("parent", async (sp, token) =>
        {
            parentId = sp.GetRequiredService<IAuditLog>().Current.Match(c => c.OperationId, () => Guid.Empty);
            sp.GetRequiredService<ConfigDbContext>().Settings.Add(new Setting { Name = "p", Value = "1" });
            sp.GetRequiredService<IAuditLog>().Record(new AuditEvent("p.set"));
            return await executor.ExecuteAsync<IAuditLog, Unit>("child", TransactionPolicy.RequiresNew, (childLog, _) =>
            {
                childLog.Record(new AuditEvent("child.noted"));
                return Done();
            }, token);
        });

        result.Should().BeRight();
        var audits = host.Audits();
        audits.Should().HaveCount(2);
        var child = audits.Single(a => a.Operation == "child");
        child.ParentOperationId.Should().Be(parentId);
        audits.Single(a => a.Operation == "parent").OperationId.Should().Be(parentId).And.NotBe(child.OperationId);
    }

    [Fact]
    public async Task A2_ServiceResolvedRequiresNew_KeepsItsCommittedRecordWhenTheCallerRollsBack()
    {
        await using var host = new ConfigHost().WithAudit(log => log.RequireAuditedOperation()).Build();
        await using var scope = host.Scope();
        var executor = scope.ServiceProvider.GetRequiredService<IAuditedExecutor>();

        var result = await executor.ExecuteAsync<IServiceProvider, Unit>("outer", async (_, token) =>
        {
            (await executor.ExecuteAsync<IAuditLog, Unit>("inner", TransactionPolicy.RequiresNew, (log, _) =>
            {
                log.Record(new AuditEvent("inner.done"));
                return Done();
            }, token)).Should().BeRight();
            return Left<Exception, Unit>(new InvalidOperationException("outer fails"));
        });

        result.Should().BeLeft();
        var audits = host.Audits();
        audits.Should().Contain(a => a.Operation == "inner" && a.Outcome == AuditOutcome.Succeeded && a.Source == AuditRecordSource.Operation);
        audits.Should().Contain(a => a.Operation == "outer" && a.Outcome == AuditOutcome.Failed);
        audits.Should().HaveCount(2);
    }

    [Fact]
    public async Task Completeness_ChangeWithoutARecordFailsWithAuditRecordMissing()
    {
        await using var host = new ConfigHost().WithAudit(log => log.RequireAuditedOperation()).Build();
        await using var scope = host.Scope();
        var executor = scope.ServiceProvider.GetRequiredService<IAuditedExecutor>();

        var result = await executor.ExecuteAsync<IServiceProvider, Unit>("no-record", (sp, _) =>
        {
            sp.GetRequiredService<ConfigDbContext>().Settings.Add(new Setting { Name = "x" });
            return Done();
        });

        result.LeftOrNull().Should().BeOfType<AuditRecordMissingException>();
        host.Settings().Should().BeEmpty();
        host.Failures().Should().ContainSingle().Which.ReasonCode.Should().Be("audit-missing");
    }

    [Fact]
    public async Task A4_RequireAuditedOperation_RejectsOutsideAndAcceptsInside()
    {
        await using var host = new ConfigHost().WithAudit(log => log.RequireAuditedOperation()).Build();
        await using var scope = host.Scope();
        var db = scope.ServiceProvider.GetRequiredService<ConfigDbContext>();

        db.Settings.Add(new Setting { Name = "x" });
        var outside = () => db.SaveChangesAsync();
        await outside.Should().ThrowAsync<AuditOperationRequiredException>();
        host.Spy.Commands.Should().NotContain(c => c.Contains("INSERT INTO \"Settings\""));
        host.Settings().Should().BeEmpty();
        db.ChangeTracker.Clear();

        var executor = scope.ServiceProvider.GetRequiredService<IAuditedExecutor>();
        (await executor.ExecuteAsync<IServiceProvider, Unit>("inside", (sp, _) =>
        {
            sp.GetRequiredService<ConfigDbContext>().Settings.Add(new Setting { Name = "y" });
            sp.GetRequiredService<IAuditLog>().Record(new AuditEvent("y.set"));
            return Done();
        })).Should().BeRight();
        host.Settings().Should().ContainSingle().Which.Name.Should().Be("y");

        // Migrations and queries are unaffected.
        await using var other = host.Scope();
        (await other.ServiceProvider.GetRequiredService<ConfigDbContext>().Settings.CountAsync()).Should().Be(1);
    }

    [Fact]
    public async Task A5_TwoLogs_RecordsStayInTheirOwnStore_AndANestedOperationIsAChildWithItsOwnTransaction()
    {
        await using var host = new ConfigHost().WithAudit(log => log.RequireAuditedOperation()).WithOtherStore("other", log => log.RequireAuditedOperation()).Build();
        await using var scope = host.Scope();
        var executor = scope.ServiceProvider.GetRequiredService<IAuditedExecutor>();
        Guid configId = default;

        var result = await executor.ExecuteAsync<IServiceProvider, Unit>("config.op", async (sp, token) =>
        {
            configId = sp.GetRequiredService<IAuditLog>().Current.Match(c => c.OperationId, () => Guid.Empty);
            sp.GetRequiredService<ConfigDbContext>().Settings.Add(new Setting { Name = "c" });
            sp.GetRequiredService<IAuditLog>().Record(new AuditEvent("c.set"));
            return await executor.ExecuteAsync<IServiceProvider, Unit>("other.op", new TransactionPolicy(StoreKey: "other", Propagation: TransactionPropagation.RequiresNew),
                (inner, _) =>
                {
                    inner.GetRequiredService<OtherDbContext>().Notes.Add(new Note { Text = "n" });
                    inner.GetRequiredService<IAuditLog>().Record(new AuditEvent("n.set"));
                    return Done();
                }, token);
        });

        result.Should().BeRight();
        host.Audits().Should().ContainSingle().Which.Operation.Should().Be("config.op");
        await using var read = host.Scope();
        var other = read.ServiceProvider.GetRequiredService<OtherDbContext>();
        var record = other.AuditRecords().Single();
        record.Operation.Should().Be("other.op");
        record.ParentOperationId.Should().Be(configId);
    }

    [Fact]
    public async Task A16_ExecutorRefusesSupportsAndSuppressAtTheCall_AndAStoreWithoutALogBeforeAnyWork()
    {
        await using var host = new ConfigHost().WithAudit().Build();
        await using var scope = host.Scope();
        var executor = scope.ServiceProvider.GetRequiredService<IAuditedExecutor>();
        var entered = 0;

        foreach (var policy in new[] { TransactionPolicy.Supports, TransactionPolicy.Suppress })
        {
            var closure = () => executor.ExecuteAsync("x", policy, _ => { entered++; return Done(); });
            await closure.Should().ThrowAsync<ArgumentException>();
            var resolved = () => executor.ExecuteAsync<IServiceProvider, Unit>("x", policy, (_, _) => { entered++; return Done(); });
            await resolved.Should().ThrowAsync<ArgumentException>();
        }

        var noLog = await executor.ExecuteAsync("x", new TransactionPolicy(StoreKey: "unknown"), _ => { entered++; return Done(); });
        noLog.LeftOrNull().Should().BeOfType<AuditConfigurationException>();
        entered.Should().Be(0);
        host.Audits().Should().BeEmpty();
    }

    [Fact]
    public async Task A16_RecordWithoutAnOpenOperationThrows()
    {
        await using var host = new ConfigHost().WithAudit().Build();
        await using var scope = host.Scope();
        var log = scope.ServiceProvider.GetRequiredService<IAuditLog>();

        var record = () => log.Record(new AuditEvent("x"));
        record.Should().Throw<AuditOperationRequiredException>();
        var failed = () => log.Record(new AuditEvent("x") { Outcome = AuditOutcome.Failed });
        failed.Should().Throw<ArgumentException>();
        log.Current.IsNone.Should().BeTrue();
    }
}
