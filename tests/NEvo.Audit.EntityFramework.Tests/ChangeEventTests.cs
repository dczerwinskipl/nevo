using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace NEvo.Audit.EntityFramework.Tests;

/// <summary>A3, A19, A20, A23: automatic change events, secret values, finalized keys, recorded types need an operation.</summary>
public sealed class ChangeEventTests
{
    private static Task<Either<Exception, Unit>> Done() => Task.FromResult<Either<Exception, Unit>>(Unit.Default);

    private static string[] AllText(IEnumerable<AuditRecord> records) =>
        records.SelectMany(r => typeof(AuditRecord).GetProperties()
            .Where(p => p.PropertyType == typeof(string))
            .Select(p => (string?)p.GetValue(r) ?? "")).ToArray();

    private static ConfigHost WithSettings(Action<ChangeRecordOptions<Setting>>? options = null)
        => new ConfigHost().WithAudit(log => log.RequireAuditedOperation().RecordChangesOf<Setting>(options));

    private static async Task<Either<Exception, Unit>> Run(ConfigHost host, string operation, Func<ConfigDbContext, Task> work)
    {
        await using var scope = host.Scope();
        return await scope.ServiceProvider.GetRequiredService<IAuditedExecutor>().ExecuteAsync<ConfigDbContext, Unit>(operation, async (db, token) =>
        {
            await work(db);
            return Unit.Default;
        });
    }

    [Fact]
    public async Task A3_AddModifyDelete_WriteOneEventEach_WithKeysChangedNamesAndRedactedSensitiveValues()
    {
        await using var host = WithSettings(c => c.IncludeValues().RedactValuesWhen(s => s.IsSecret || AuditRedaction.IsSensitiveName(s.Name))).Build();
        var theme = new Setting { Name = "ui.theme", Value = "dark" };
        var token = new Setting { Name = "api-token", Value = "tok-123" };

        (await Run(host, "add", async db => { db.Settings.AddRange(theme, token); await db.SaveChangesAsync(); })).Should().BeRight();
        (await Run(host, "modify", async db =>
        {
            (await db.Settings.FindAsync(theme.Id))!.Value = "light";
            (await db.Settings.FindAsync(token.Id))!.Value = "tok-456";
        })).Should().BeRight();
        (await Run(host, "delete", async db => db.Settings.Remove((await db.Settings.FindAsync(theme.Id))!))).Should().BeRight();

        var audits = host.Audits();
        audits.Where(a => a.Action == "Setting.added").Select(a => a.Target).Should().BeEquivalentTo([theme.Id.ToString(), token.Id.ToString()]);
        var modified = audits.Where(a => a.Action == "Setting.modified").ToList();
        modified.Should().HaveCount(2);
        modified.Single(a => a.Target == theme.Id.ToString()).Details.Should().Contain("\"changed\":\"Value\"").And.Contain("dark").And.Contain("light");
        modified.Single(a => a.Target == token.Id.ToString()).Details.Should().Contain("[redacted]").And.NotContain("tok-");
        audits.Should().ContainSingle(a => a.Action == "Setting.deleted" && a.Target == theme.Id.ToString());
        AllText(audits).Should().NotContain(t => t.Contains("tok-123") || t.Contains("tok-456"));
        audits.Should().OnlyContain(a => a.Source == AuditRecordSource.Operation && a.Outcome == AuditOutcome.Succeeded);
    }

    [Fact]
    public async Task A19_SecretValuesNeverAppearInTheAuditTable_AndExcludeOmitsTheProperty()
    {
        await using var host = WithSettings(c => c.IncludeValues().RedactValuesWhen(s => s.IsSecret || AuditRedaction.IsSensitiveName(s.Name))).Build();
        var key = new Setting { Name = "api-key:c1", Value = "SECRET-ONE", IsSecret = true };
        var password = new Setting { Name = "smtp.password", Value = "SECRET-PWD" };
        var theme = new Setting { Name = "ui.theme", Value = "OLD-THEME" };

        (await Run(host, "create", async db => db.Settings.AddRange(key, password, theme))).Should().BeRight();
        (await Run(host, "rotate", async db =>
        {
            (await db.Settings.FindAsync(key.Id))!.Value = "SECRET-TWO";
            (await db.Settings.FindAsync(password.Id))!.Value = "SECRET-PWD2";
            (await db.Settings.FindAsync(theme.Id))!.Value = "NEW-THEME";
        })).Should().BeRight();
        (await Run(host, "delete", async db => db.Settings.Remove((await db.Settings.FindAsync(key.Id))!))).Should().BeRight();

        var text = AllText(host.Audits());
        foreach (var secret in new[] { "SECRET-ONE", "SECRET-TWO", "SECRET-PWD", "SECRET-PWD2" })
            text.Should().NotContain(t => t.Contains(secret), secret);
        text.Should().Contain(t => t.Contains("[redacted]"));
        var themeEvent = host.Audits().Single(a => a.Action == "Setting.modified" && a.Target == theme.Id.ToString());
        themeEvent.Details.Should().Contain("OLD-THEME").And.Contain("NEW-THEME");
    }

    [Fact]
    public async Task A19_ReclassificationInOneSave_RedactsBothValues_InBothDirections()
    {
        await using var host = WithSettings(c => c.IncludeValues().RedactValuesWhen(s => s.IsSecret || AuditRedaction.IsSensitiveName(s.Name))).Build();
        var secretToPlain = new Setting { Name = "plain-a", Value = "V-A-OLD", IsSecret = true };
        var plainToSecret = new Setting { Name = "plain-b", Value = "V-B-OLD" };
        var renamedAway = new Setting { Name = "smtp.password", Value = "V-C-OLD" };
        var renamedIn = new Setting { Name = "ui.note", Value = "V-D-OLD" };
        host.SeedSettings(secretToPlain, plainToSecret, renamedAway, renamedIn);

        (await Run(host, "reclassify", async db =>
        {
            var a = (await db.Settings.FindAsync(secretToPlain.Id))!;
            a.IsSecret = false;
            a.Value = "V-A-NEW";
            var b = (await db.Settings.FindAsync(plainToSecret.Id))!;
            b.IsSecret = true;
            b.Value = "V-B-NEW";
            var c = (await db.Settings.FindAsync(renamedAway.Id))!;
            c.Name = "ui.note";
            c.Value = "V-C-NEW";
            var d = (await db.Settings.FindAsync(renamedIn.Id))!;
            d.Name = "smtp.password";
            d.Value = "V-D-NEW";
        })).Should().BeRight();

        var text = AllText(host.Audits());
        foreach (var value in new[] { "V-A-OLD", "V-A-NEW", "V-B-OLD", "V-B-NEW", "V-C-OLD", "V-C-NEW", "V-D-OLD", "V-D-NEW" })
            text.Should().NotContain(t => t.Contains(value), value);
    }

    [Fact]
    public async Task A19_UnknownOriginal_AndAThrowingPredicate_RedactTheEntry_WarnAndStillSave()
    {
        await using var attached = WithSettings(c => c.IncludeValues().RedactValuesWhen(s => s.IsSecret)).Build();
        var existing = new Setting { Name = "ui.theme", Value = "STORED" };
        attached.SeedSettings(existing);

        (await Run(attached, "update-detached", db =>
        {
            db.Settings.Update(new Setting { Id = existing.Id, Name = "ui.theme", Value = "DETACHED-NEW" });
            return Task.CompletedTask;
        })).Should().BeRight();
        AllText(attached.Audits()).Should().NotContain(t => t.Contains("DETACHED-NEW") || t.Contains("STORED"));
        attached.Logs.Entries.Should().Contain(e => e.Level == LogLevel.Warning);

        await using var throwing = WithSettings(c => c.IncludeValues().RedactValuesWhen(_ => throw new InvalidOperationException("predicate"))).Build();
        var row = new Setting { Name = "x", Value = "THROWN-VALUE" };
        (await Run(throwing, "throwing", async db => db.Settings.Add(row))).Should().BeRight();
        throwing.Settings().Should().ContainSingle();
        AllText(throwing.Audits()).Should().NotContain(t => t.Contains("THROWN-VALUE"));
        throwing.Logs.Entries.Should().Contain(e => e.Level == LogLevel.Warning);
    }

    [Fact]
    public async Task A19_ExcludeOmitsThePropertyFromNamesAndValues_AndNamesOnlyIsTheDefault()
    {
        await using var excluded = WithSettings(c => c.IncludeValues().Exclude(s => s.Value)).Build();
        (await Run(excluded, "add", async db => db.Settings.Add(new Setting { Name = "n", Value = "HIDDEN" }))).Should().BeRight();
        var details = excluded.Audits().Single().Details!;
        details.Should().Contain("Name").And.NotContain("Value").And.NotContain("HIDDEN");

        await using var namesOnly = WithSettings().Build();
        (await Run(namesOnly, "add", async db => db.Settings.Add(new Setting { Name = "n", Value = "NOT-CAPTURED" }))).Should().BeRight();
        namesOnly.Audits().Single().Details.Should().Contain("\"changed\"").And.NotContain("NOT-CAPTURED");
    }

    [Fact]
    public async Task A20_Targets_AreTheFinalKeys_AndAFailingRecordFlushRollsBackBoth()
    {
        await using var host = new ConfigHost().WithAudit(log => log.RequireAuditedOperation()
            .RecordChangesOf<Counter>().RecordChangesOf<TenantItem>().RecordChangesOf<Setting>()).Build();
        var setting = new Setting { Name = "s" };

        (await Run(host, "keys", async db =>
        {
            db.Counters.Add(new Counter { Label = "c" });
            db.TenantItems.Add(new TenantItem { TenantId = "t1", Code = "c1", Text = "x" });
            db.Settings.Add(setting);
        })).Should().BeRight();

        var audits = host.Audits();
        audits.Single(a => a.Action == "Counter.added").Target.Should().Be("1");
        audits.Single(a => a.Action == "TenantItem.added").Target.Should().Be("TenantId=t1,Code=c1");
        audits.Single(a => a.Action == "Setting.added").Target.Should().Be(setting.Id.ToString());

        host.Spy.FailNextAuditInserts(1);
        var failed = await Run(host, "failing", async db => db.Counters.Add(new Counter { Label = "lost" }));

        failed.Should().BeLeft();
        host.Read(db => db.Counters.AsNoTracking().ToList()).Should().ContainSingle();
        host.Failures().Should().ContainSingle(f => f.Operation == "failing").Which.ReasonCode.Should().Be("audit-write-failed");
        host.Audits().Where(a => a.Operation == "failing").Should().OnlyContain(a => a.Source == AuditRecordSource.FinalOutcome);
    }

    [Fact]
    public async Task A23_ARecordedTypeOutsideAnOperation_IsRejectedBeforeSql_WithOrWithoutRequireAuditedOperation()
    {
        await using var host = new ConfigHost().WithAudit(log => log.RecordChangesOf<Setting>().RecordChangesOf<Counter>()).Build();
        await using var scope = host.Scope();
        var db = scope.ServiceProvider.GetRequiredService<ConfigDbContext>();

        db.Settings.Add(new Setting { Name = "standalone" });
        await ((Func<Task>)(() => db.SaveChangesAsync())).Should().ThrowAsync<AuditOperationRequiredException>();
        db.ChangeTracker.Clear();
        db.Counters.Add(new Counter { Label = "generated" });
        await ((Func<Task>)(() => db.SaveChangesAsync())).Should().ThrowAsync<AuditOperationRequiredException>();
        db.ChangeTracker.Clear();
        host.Spy.Commands.Should().NotContain(c => c.Contains("INSERT"));
        host.Settings().Should().BeEmpty();
        host.Audits().Should().BeEmpty();

        // An unrecorded entity is saved (row 6).
        db.SettingDrafts.Add(new SettingDraft { Text = "draft", ExpiresAt = DateTimeOffset.UtcNow });
        (await db.SaveChangesAsync()).Should().Be(1);

        // Bulk DML on the log is rejected outside an operation, on both executions.
        for (var i = 0; i < 2; i++)
        {
            var bulk = () => db.Settings.Where(s => s.Name == "x").ExecuteUpdateAsync(u => u.SetProperty(s => s.Value, "y"));
            await bulk.Should().ThrowAsync<AuditOperationRequiredException>();
            var draftBulk = () => db.SettingDrafts.ExecuteDeleteAsync();
            await draftBulk.Should().ThrowAsync<AuditOperationRequiredException>("any bulk command of a log that records changes fails closed");
        }

        // Inside an operation the same save gives one event with the final key.
        (await scope.ServiceProvider.GetRequiredService<IAuditedExecutor>().ExecuteAsync<IServiceProvider, Unit>("inside", (sp, _) =>
        {
            sp.GetRequiredService<ConfigDbContext>().Counters.Add(new Counter { Label = "ok" });
            return Done();
        })).Should().BeRight();
        host.Audits().Should().ContainSingle(a => a.Action == "Counter.added").Which.Target.Should().Be("1");
    }
}
