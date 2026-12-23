using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NEvo.Transactions;

namespace NEvo.Audit.EntityFramework.Tests;

/// <summary>
/// Review attempt 1: an audited operation's entry applies only to writes in its own transaction (A2), and a recorded entity's
/// original values are trusted only when they came from the store (A19).
/// </summary>
public sealed class ReviewFixTests
{
    private static ConfigHost Host(Action<ChangeRecordOptions<Setting>>? options = null)
        => new ConfigHost().WithAudit(log => log.RequireAuditedOperation().RecordChangesOf<Setting>(options ?? (c => c.IncludeValues())));

    private static string[] AllText(IEnumerable<AuditRecord> records) =>
        records.SelectMany(r => typeof(AuditRecord).GetProperties()
            .Where(p => p.PropertyType == typeof(string))
            .Select(p => (string?)p.GetValue(r) ?? "")).ToArray();

    // ---- Blocking 1 ------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A2_AnUnauditedRequiresNewChild_CannotSaveARecordedEntityAgainstTheParentsEntry()
    {
        await using var host = Host().Build();
        await using var scope = host.Scope();
        var audited = scope.ServiceProvider.GetRequiredService<IAuditedExecutor>();
        var plain = scope.ServiceProvider.GetRequiredService<ITransactionalExecutor>();
        Either<Exception, Unit> child = default;

        var result = await audited.ExecuteAsync<IServiceProvider, Unit>("outer", async (_, token) =>
        {
            child = await plain.ExecuteAsync<ConfigDbContext, Unit>(TransactionPolicy.RequiresNew, async (db, ct) =>
            {
                db.Settings.Add(new Setting { Name = "child", Value = "CHILD-VALUE" });
                await db.SaveChangesAsync(ct);
                return Unit.Default;
            }, token);
            return Left<Exception, Unit>(new InvalidOperationException("parent rolls back"));
        });

        result.Should().BeLeft();
        child.LeftOrNull().Should().BeOfType<AuditOperationRequiredException>();
        host.Settings().Should().BeEmpty("the child's save was rejected before SQL, so nothing committed independently");
        host.Spy.Commands.Should().NotContain(c => c.Contains("INSERT INTO \"Settings\""));
        AllText(host.Audits()).Should().NotContain(t => t.Contains("CHILD-VALUE"));
        host.Audits().Should().ContainSingle(a => a.Source == AuditRecordSource.FinalOutcome && a.Operation == "outer");
    }

    [Fact]
    public async Task A2_AnUnauditedRequiresNewChild_CannotRecordThroughTheParentsLog()
    {
        await using var host = Host().Build();
        await using var scope = host.Scope();
        var audited = scope.ServiceProvider.GetRequiredService<IAuditedExecutor>();
        var plain = scope.ServiceProvider.GetRequiredService<ITransactionalExecutor>();
        Either<Exception, Unit> child = default;

        await audited.ExecuteAsync<IServiceProvider, Unit>("outer", async (sp, token) =>
        {
            var log = sp.GetRequiredService<IAuditLog>();
            child = await plain.ExecuteAsync<IAuditLog, Unit>(TransactionPolicy.RequiresNew, (childLog, _) =>
            {
                childLog.Current.IsNone.Should().BeTrue("the child runs in a different transaction than the parent's operation");
                childLog.Record(new AuditEvent("child.noted"));
                return Task.FromResult<Either<Exception, Unit>>(Unit.Default);
            }, token);
            log.Record(new AuditEvent("outer.done"));
            return Unit.Default;
        });

        child.LeftOrNull().Should().BeOfType<AuditOperationRequiredException>();
        host.Audits().Should().ContainSingle().Which.Action.Should().Be("outer.done");
    }

    [Fact]
    public async Task A2_AJoinedRequiredChild_StillSavesAndRecordsInTheParentsTransaction()
    {
        await using var host = Host().Build();
        await using var scope = host.Scope();
        var audited = scope.ServiceProvider.GetRequiredService<IAuditedExecutor>();
        var plain = scope.ServiceProvider.GetRequiredService<ITransactionalExecutor>();
        var db = scope.ServiceProvider.GetRequiredService<ConfigDbContext>();

        var result = await audited.ExecuteAsync<Unit>("outer", async token =>
            await plain.ExecuteAsync<Unit>(TransactionPolicy.Required, async ct =>
            {
                db.Settings.Add(new Setting { Name = "joined", Value = "v" });
                await db.SaveChangesAsync(ct);
                return Unit.Default;
            }, token));

        result.Should().BeRight();
        host.Settings().Should().ContainSingle();
        host.Audits().Should().ContainSingle(a => a.Action == "Setting.added" && a.Operation == "outer" && a.Source == AuditRecordSource.Operation);
    }

    [Fact]
    public async Task A2_AnAuditedRequiresNewChild_RecordsInItsOwnTransaction_AndSurvivesTheParentsRollback()
    {
        await using var host = Host().Build();
        await using var scope = host.Scope();
        var audited = scope.ServiceProvider.GetRequiredService<IAuditedExecutor>();

        var result = await audited.ExecuteAsync<IServiceProvider, Unit>("outer", async (_, token) =>
        {
            (await audited.ExecuteAsync<ConfigDbContext, Unit>("inner", TransactionPolicy.RequiresNew, (db, _) =>
            {
                db.Settings.Add(new Setting { Name = "inner", Value = "v" });
                return Task.FromResult<Either<Exception, Unit>>(Unit.Default);
            }, token)).Should().BeRight();
            return Left<Exception, Unit>(new InvalidOperationException("parent rolls back"));
        });

        result.Should().BeLeft();
        host.Settings().Should().ContainSingle(s => s.Name == "inner");
        host.Audits().Should().Contain(a => a.Operation == "inner" && a.Action == "Setting.added" && a.Source == AuditRecordSource.Operation);
    }

    // ---- Blocking 2 ------------------------------------------------------------------------------------------------------

    private static async Task<Either<Exception, Unit>> Run(ConfigHost host, Func<ConfigDbContext, Task> work)
    {
        await using var scope = host.Scope();
        return await scope.ServiceProvider.GetRequiredService<IAuditedExecutor>().ExecuteAsync<ConfigDbContext, Unit>("op", async (db, _) =>
        {
            await work(db);
            return Unit.Default;
        });
    }

    private static Setting StoredSecret() => new() { Name = "api-key", Value = "STORED-SECRET", IsSecret = true };

    [Fact]
    public async Task A19_ADetachedUpdate_ThatChangesAValueAgain_ExposesNeitherTheClientNorTheStoredValues()
    {
        await using var host = Host(c => c.IncludeValues().RedactValuesWhen(s => s.IsSecret)).Build();
        var stored = StoredSecret();
        host.SeedSettings(stored);

        (await Run(host, db =>
        {
            var claimed = new Setting { Id = stored.Id, Name = "ui.theme", Value = "CLIENT-A", IsSecret = false };
            db.Settings.Update(claimed);
            claimed.Value = "CLIENT-B";
            return Task.CompletedTask;
        })).Should().BeRight();

        AllText(host.Audits()).Should().NotContain(t => t.Contains("STORED-SECRET") || t.Contains("CLIENT-A") || t.Contains("CLIENT-B") || t.Contains("ui.theme"));
        host.Audits().Should().ContainSingle(a => a.Action == "Setting.modified");
        host.Logs.Entries.Should().Contain(e => e.Level == LogLevel.Warning);
    }

    [Fact]
    public async Task A19_APartialAttach_RedactsTheEntry()
    {
        await using var host = Host(c => c.IncludeValues().RedactValuesWhen(s => s.IsSecret)).Build();
        var stored = StoredSecret();
        host.SeedSettings(stored);

        (await Run(host, db =>
        {
            var partial = new Setting { Id = stored.Id };
            db.Attach(partial);
            partial.Value = "PARTIAL-NEW";
            return Task.CompletedTask;
        })).Should().BeRight();

        AllText(host.Audits()).Should().NotContain(t => t.Contains("PARTIAL-NEW") || t.Contains("STORED-SECRET"));
        host.Audits().Should().ContainSingle(a => a.Action == "Setting.modified");
    }

    [Fact]
    public async Task A19_ADetachedDelete_RedactsTheEntry()
    {
        await using var host = Host(c => c.IncludeValues().RedactValuesWhen(s => s.IsSecret)).Build();
        var stored = StoredSecret();
        host.SeedSettings(stored);

        (await Run(host, db =>
        {
            db.Settings.Remove(new Setting { Id = stored.Id, Name = "public-looking", Value = "CLAIMED", IsSecret = false });
            return Task.CompletedTask;
        })).Should().BeRight();

        host.Settings().Should().BeEmpty();
        AllText(host.Audits()).Should().NotContain(t => t.Contains("CLAIMED") || t.Contains("STORED-SECRET") || t.Contains("public-looking"));
        host.Audits().Should().ContainSingle(a => a.Action == "Setting.deleted");
    }

    [Fact]
    public async Task A19_DetachingAndReattaching_LosesTheStoreProvenance()
    {
        await using var host = Host(c => c.IncludeValues().RedactValuesWhen(s => s.IsSecret)).Build();
        var stored = StoredSecret();
        host.SeedSettings(stored);

        (await Run(host, async db =>
        {
            var loaded = (await db.Settings.FindAsync(stored.Id))!;
            db.Entry(loaded).State = EntityState.Detached;
            loaded.IsSecret = false;
            loaded.Value = "REATTACHED-NEW";
            db.Attach(loaded);
            db.Entry(loaded).Property(s => s.Value).IsModified = true;
        })).Should().BeRight();

        AllText(host.Audits()).Should().NotContain(t => t.Contains("STORED-SECRET") || t.Contains("REATTACHED-NEW"));
    }

    [Fact]
    public async Task A19_ClearingTheChangeTracker_AndReattaching_LosesTheStoreProvenance()
    {
        await using var host = Host(c => c.IncludeValues().RedactValuesWhen(s => s.IsSecret)).Build();
        var stored = StoredSecret();
        host.SeedSettings(stored);

        (await Run(host, async db =>
        {
            var loaded = (await db.Settings.FindAsync(stored.Id))!;
            db.ChangeTracker.Clear();                                    // raises no StateChanged events
            loaded.IsSecret = false;
            db.Settings.Attach(loaded);
            loaded.Value = "AFTER-CLEAR-NEW";
        })).Should().BeRight();

        AllText(host.Audits()).Should().NotContain(t => t.Contains("STORED-SECRET") || t.Contains("AFTER-CLEAR-NEW"));
        host.Audits().Should().ContainSingle(a => a.Action == "Setting.modified");
        host.Logs.Entries.Should().Contain(e => e.Level == LogLevel.Warning);
    }

    [Fact]
    public async Task A19_AnAddedEntity_IsTrustedOnlyAfterItsSaveSucceeded()
    {
        await using var host = Host(c => c.IncludeValues().RedactValuesWhen(s => s.IsSecret)).Build();

        (await Run(host, async db =>
        {
            var added = new Setting { Name = "added", Value = "ADDED-OLD", IsSecret = true };
            db.Settings.Add(added);
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
            added.IsSecret = false;
            db.Settings.Attach(added);
            added.Value = "ADDED-NEW";
        })).Should().BeRight();

        var audits = host.Audits();
        AllText(audits).Should().NotContain(t => t.Contains("ADDED-OLD") || t.Contains("ADDED-NEW"));
        audits.Select(a => a.Action).Should().BeEquivalentTo("Setting.added", "Setting.modified");
        audits.Single(a => a.Action == "Setting.added").Details.Should().Contain("[redacted]");
    }

    [Fact]
    public async Task A2_ClearingTheTrackerAfterTheSoleSave_DoesNotLoseTheAutomaticEvent()
    {
        await using var host = Host().Build();

        (await Run(host, async db =>
        {
            db.Settings.Add(new Setting { Name = "sole", Value = "v" });
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();                                    // drops the event the save just added
        })).Should().BeRight();

        host.Settings().Should().ContainSingle();
        host.Audits().Should().ContainSingle(a => a.Action == "Setting.added" && a.Source == AuditRecordSource.Operation);
    }

    [Fact]
    public async Task A2_ClearingTheTrackerAfterAnExplicitRecord_DoesNotLoseIt_AndRecordsAreWrittenOnce()
    {
        await using var host = Host().Build();
        await using var scope = host.Scope();
        var audited = scope.ServiceProvider.GetRequiredService<IAuditedExecutor>();

        var result = await audited.ExecuteAsync<IServiceProvider, Unit>("op", async (sp, _) =>
        {
            var db = sp.GetRequiredService<ConfigDbContext>();
            db.Settings.Add(new Setting { Name = "x", Value = "v" });
            sp.GetRequiredService<IAuditLog>().Record(new AuditEvent("explicit.noted"));
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
            sp.GetRequiredService<IAuditLog>().Record(new AuditEvent("second.noted"));
            db.ChangeTracker.Clear();
            return Unit.Default;
        });

        result.Should().BeRight();
        host.Audits().Select(a => a.Action).Should().BeEquivalentTo("explicit.noted", "Setting.added", "second.noted");
    }

    [Fact]
    public async Task A2_ARolledBackExplicitRecord_IsNotCarriedIntoTheNextTransactionOfTheSameScope()
    {
        await using var host = Host().Build();
        await using var scope = host.Scope();
        var audited = scope.ServiceProvider.GetRequiredService<IAuditedExecutor>();
        var log = scope.ServiceProvider.GetRequiredService<IAuditLog>();

        (await audited.ExecuteAsync<Unit>("first", _ =>
        {
            log.Record(new AuditEvent("rolled.back"));
            return Task.FromResult(Left<Exception, Unit>(new InvalidOperationException("fails before any flush")));
        })).Should().BeLeft();
        (await audited.ExecuteAsync<Unit>("second", _ =>
        {
            log.Record(new AuditEvent("good"));
            return Task.FromResult<Either<Exception, Unit>>(Unit.Default);
        })).Should().BeRight();

        host.Audits().Select(a => a.Action).Should().BeEquivalentTo("operation.failed", "good");
    }

    [Fact]
    public async Task A2_ARolledBackAutomaticEvent_IsNotCarriedIntoTheNextTransactionOfTheSameScope()
    {
        await using var host = Host().Build();
        await using var scope = host.Scope();
        var audited = scope.ServiceProvider.GetRequiredService<IAuditedExecutor>();
        var log = scope.ServiceProvider.GetRequiredService<IAuditLog>();
        var db = scope.ServiceProvider.GetRequiredService<ConfigDbContext>();

        (await audited.ExecuteAsync<Unit>("first", async token =>
        {
            db.Settings.Add(new Setting { Name = "rolled-back", Value = "v" });
            await db.SaveChangesAsync(token);                               // the automatic event is pending after this save
            return Left<Exception, Unit>(new InvalidOperationException("then fails"));
        })).Should().BeLeft();
        (await audited.ExecuteAsync<Unit>("second", _ =>
        {
            log.Record(new AuditEvent("good"));
            return Task.FromResult<Either<Exception, Unit>>(Unit.Default);
        })).Should().BeRight();

        host.Settings().Should().BeEmpty();
        host.Audits().Select(a => a.Action).Should().BeEquivalentTo("operation.failed", "good");
    }

    [Fact]
    public async Task A19_TrackedEntitiesLoadedByAQueryOrAddedAndSaved_KeepTheirPublicValues()
    {
        await using var host = Host(c => c.IncludeValues().RedactValuesWhen(s => s.IsSecret)).Build();
        var queried = new Setting { Name = "queried", Value = "Q-OLD" };
        host.SeedSettings(queried);

        (await Run(host, async db =>
        {
            (await db.Settings.SingleAsync(s => s.Id == queried.Id)).Value = "Q-NEW";
            var added = new Setting { Name = "added", Value = "A-OLD" };
            db.Settings.Add(added);
            await db.SaveChangesAsync();
            added.Value = "A-NEW";
        })).Should().BeRight();

        var text = AllText(host.Audits());
        text.Should().Contain(t => t.Contains("Q-OLD")).And.Contain(t => t.Contains("Q-NEW"));
        text.Should().Contain(t => t.Contains("A-OLD")).And.Contain(t => t.Contains("A-NEW"));
    }
}
