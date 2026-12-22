using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NEvo.Authorization;
using NEvo.Transactions;

namespace NEvo.Audit.EntityFramework.Tests;

/// <summary>A7, A9/A18, A11, A17: denial rows, commit-fault reconciliation, append-only, execution-time admission.</summary>
public sealed class EnforcementTests
{
    private static Task<Either<Exception, Unit>> Done() => Task.FromResult<Either<Exception, Unit>>(Unit.Default);

    [Fact]
    public async Task A7_DirectExecutor_ADeniedResultWritesOneDeniedFinalOutcomeRecord()
    {
        await using var host = new ConfigHost().WithAudit(log => log.RequireAuditedOperation()).Build();
        await using var scope = host.Scope();
        var executor = scope.ServiceProvider.GetRequiredService<IAuditedExecutor>();
        var audit = scope.ServiceProvider.GetRequiredService<IAuditLog>();
        Guid operationId = default;

        var result = await executor.ExecuteAsync<IServiceProvider, Unit>("config.denied", (sp, _) =>
        {
            operationId = audit.Current.Match(c => c.OperationId, () => Guid.Empty);
            sp.GetRequiredService<ConfigDbContext>().Settings.Add(new Setting { Name = "d" });
            return Task.FromResult(Left<Exception, Unit>(new PermissionDeniedException(PermissionId.Parse("config.write"))));
        });

        result.Should().BeLeft();
        host.Settings().Should().BeEmpty();
        var record = host.Audits().Should().ContainSingle().Subject;
        record.Outcome.Should().Be(AuditOutcome.Denied);
        record.ReasonCode.Should().Be("permission-denied");
        record.Source.Should().Be(AuditRecordSource.FinalOutcome);
        record.OperationId.Should().Be(operationId);
    }

    [Theory]
    [InlineData(CommitFault.CommitThenThrow)]
    [InlineData(CommitFault.ThrowWithoutCommit)]
    public async Task A9_CommitFault_ReconcilesByOperationIdWithoutDuplicatingOrLosingTheRecord(CommitFault fault)
    {
        await using var host = new ConfigHost().WithAudit(log => log.RequireAuditedOperation()).Build();
        await using var scope = host.Scope();
        var executor = scope.ServiceProvider.GetRequiredService<IAuditedExecutor>();
        host.Commits.Arm(fault);

        var result = await executor.ExecuteAsync<IServiceProvider, Unit>("config.commit-fault", (sp, _) =>
        {
            sp.GetRequiredService<ConfigDbContext>().Settings.Add(new Setting { Name = "c" });
            sp.GetRequiredService<IAuditLog>().Record(new AuditEvent("setting.set", "c"));
            return Done();
        });

        var audits = host.Audits().Where(a => a.Operation == "config.commit-fault").ToList();
        if (fault == CommitFault.CommitThenThrow)
        {
            // The data and the Operation record committed together: exactly one Succeeded record, never a second failure row.
            host.Settings().Should().ContainSingle();
            audits.Should().ContainSingle().Which.Outcome.Should().Be(AuditOutcome.Succeeded);
        }
        else
        {
            result.Should().BeLeft();
            host.Settings().Should().BeEmpty();
            audits.Should().ContainSingle().Which.Source.Should().Be(AuditRecordSource.FinalOutcome);
            audits[0].Outcome.Should().NotBe(AuditOutcome.Succeeded);
        }
    }

    [Fact]
    public async Task A11_AuditRecords_AreAppendOnlyAndCannotBeForged()
    {
        await using var host = new ConfigHost().WithAudit().Build();
        await using var scope = host.Scope();
        var executor = scope.ServiceProvider.GetRequiredService<IAuditedExecutor>();
        (await executor.ExecuteAsync<IServiceProvider, Unit>("seed", (sp, _) =>
        {
            sp.GetRequiredService<IAuditLog>().Record(new AuditEvent("seed"));
            return Done();
        })).Should().BeRight();

        await using var other = host.Scope();
        var db = other.ServiceProvider.GetRequiredService<ConfigDbContext>();
        var stored = await db.Set<AuditRecord>().FirstAsync();
        db.Entry(stored).Property(r => r.Action).CurrentValue = "tampered";
        host.Spy.Clear();
        var modify = async () => await db.SaveChangesAsync();
        await modify.Should().ThrowAsync<AuditConfigurationException>();
        db.ChangeTracker.Clear();

        var tracked = await db.Set<AuditRecord>().FirstAsync();
        db.Remove(tracked);
        var delete = async () => await db.SaveChangesAsync();
        await delete.Should().ThrowAsync<AuditConfigurationException>();
        db.ChangeTracker.Clear();

        var forged = (AuditRecord)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(AuditRecord));
        db.Add(forged);
        var forge = async () => await db.SaveChangesAsync();
        await forge.Should().ThrowAsync<AuditConfigurationException>();

        host.Spy.Commands.Should().NotContain(c => c.Contains("UPDATE \"audit_records\"") || c.Contains("DELETE FROM \"audit_records\"") || c.Contains("INSERT INTO \"audit_records\""));
        host.Audits().Should().ContainSingle().Which.Action.Should().Be("seed");
    }

    [Fact]
    public async Task A17_BulkDmlOnTheAuditTable_IsRejectedAtCompilation()
    {
        await using var host = new ConfigHost().WithAudit().Build();
        await using var scope = host.Scope();
        var db = scope.ServiceProvider.GetRequiredService<ConfigDbContext>();

        var delete = async () => await db.AuditRecords().ExecuteDeleteAsync();
        await delete.Should().ThrowAsync<AuditConfigurationException>();
        var update = async () => await db.Set<AuditRecord>().ExecuteUpdateAsync(s => s.SetProperty(r => r.Action, "x"));
        await update.Should().ThrowAsync<AuditConfigurationException>();
        host.Spy.Commands.Should().NotContain(c => c.Contains("audit_records", StringComparison.Ordinal) && (c.StartsWith("DELETE") || c.StartsWith("UPDATE")));
    }

    [Fact]
    public async Task A17_BulkAndRawSql_AreAdmittedPerExecution()
    {
        await using var host = new ConfigHost().WithAudit(log => log.RequireAuditedOperation()).Build();
        await using var scope = host.Scope();
        var db = scope.ServiceProvider.GetRequiredService<ConfigDbContext>();
        var executor = scope.ServiceProvider.GetRequiredService<IAuditedExecutor>();

        var outside = async () => await db.Settings.ExecuteDeleteAsync();
        await outside.Should().ThrowAsync<AuditOperationRequiredException>();

        var inside = await executor.ExecuteAsync<IServiceProvider, Unit>("bulk", async (sp, token) =>
        {
            await sp.GetRequiredService<ConfigDbContext>().Settings.ExecuteDeleteAsync(token);
            sp.GetRequiredService<IAuditLog>().Record(new AuditEvent("settings.purged"));
            return Unit.Default;
        });
        inside.Should().BeRight();
        host.Audits().Should().ContainSingle().Which.Action.Should().Be("settings.purged");
    }

    [Fact]
    public async Task A17_RawSql_IsRejectedWhenTheLogRejectsIt()
    {
        await using var host = new ConfigHost().WithAudit(log => log.RejectRawSql()).Build();
        await using var scope = host.Scope();
        var db = scope.ServiceProvider.GetRequiredService<ConfigDbContext>();

        var raw = async () => await db.Database.ExecuteSqlRawAsync("DELETE FROM \"Settings\"");
        await raw.Should().ThrowAsync<AuditConfigurationException>();
    }

    [Fact]
    public async Task A17_AuditOnlyTransaction_RejectsBulkAndRaw()
    {
        await using var host = new ConfigHost().WithAudit().Build();
        await using var scope = host.Scope();
        var db = scope.ServiceProvider.GetRequiredService<ConfigDbContext>();
        AuditContextState.Of(db).AuditOnly = true;

        var bulk = async () => await db.Settings.ExecuteDeleteAsync();
        await bulk.Should().ThrowAsync<AuditConfigurationException>();
        var raw = async () => await db.Database.ExecuteSqlRawAsync("DELETE FROM \"Settings\"");
        await raw.Should().ThrowAsync<AuditConfigurationException>();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A17_GenuineAuditRecordsOutsideAnOperation_AreRejectedBeforeSqlEvenWithAnExemption(bool mixed)
    {
        var exemption = new TestMaintenanceExemption { SavesAllowed = true };
        var host = new ConfigHost();
        host.Services.AddSingleton(exemption);
        await using var _ = host.WithAudit(log => log.RequireAuditedOperation().AllowOutsideOperation<TestMaintenanceExemption>()).Build();
        await using var scope = host.Scope();
        var db = scope.ServiceProvider.GetRequiredService<ConfigDbContext>();

        db.Add(AuditRecord.Create(
            new AuditOperationInfo(Guid.NewGuid(), null, "x", ""), "a", AuditOutcome.Succeeded, AuditRecordSource.Operation, null, null, null, null, null,
            new Audit.Extensibility.AuditMetadata(null, null, null, null, null, DateTimeOffset.UtcNow), DateTimeOffset.UtcNow));
        if (mixed)
            db.FeatureFlags.Add(new FeatureFlag { Name = "beta" });

        var save = async () => await db.SaveChangesAsync();
        await save.Should().ThrowAsync<AuditOperationRequiredException>();
        host.Spy.Commands.Should().NotContain(c => c.Contains("INSERT", StringComparison.Ordinal));
        exemption.Consulted.Should().Be(0);
        host.Audits().Should().BeEmpty();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A17_AuditOnlyTransaction_RejectsWarmCachedBulkCommands(bool delete)
    {
        await using var host = new ConfigHost().WithAudit(log => log.RequireAuditedOperation()).Build();
        await using var scope = host.Scope();
        var db = scope.ServiceProvider.GetRequiredService<ConfigDbContext>();
        var executor = scope.ServiceProvider.GetRequiredService<IAuditedExecutor>();

        Task<int> Run(ConfigDbContext c, CancellationToken token = default) => delete
            ? c.Settings.Where(s => s.Name == "x").ExecuteDeleteAsync(token)
            : c.Settings.Where(s => s.Name == "x").ExecuteUpdateAsync(u => u.SetProperty(s => s.Name, "y"), token);

        // Warm the query cache inside an operation (allowed there).
        var warm = await executor.ExecuteAsync<IServiceProvider, Unit>("warm", async (sp, token) =>
        {
            await Run(sp.GetRequiredService<ConfigDbContext>(), token);
            await Run(sp.GetRequiredService<ConfigDbContext>(), token);
            sp.GetRequiredService<IAuditLog>().Record(new AuditEvent("warmed"));
            return Unit.Default;
        });
        warm.Should().BeRight();

        AuditContextState.Of(db).AuditOnly = true;
        var cached = async () => await Run(db);
        await cached.Should().ThrowAsync<AuditConfigurationException>();
    }
}
