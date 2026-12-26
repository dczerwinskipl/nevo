using FluentAssertions;
using FluentAssertions.LanguageExt;
using Microsoft.AspNetCore.Builder;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NEvo.Audit;
using NEvo.Audit.EntityFramework;
using Shop.Configuration;
using Xunit;

namespace NEvo.Documentation.Samples.Tests;

/// <summary>A15: the audit.md §11 examples run on SQLite: registration, the direct import (A5) and the maintenance exemption (A8).</summary>
public sealed class ConfigurationAuditSampleTests : IAsyncDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"nevo-audit-sample-{Guid.NewGuid():N}.db");
    private readonly WebApplication _app;

    public ConfigurationAuditSampleTests()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Configuration["ConnectionStrings:Config"] = $"Data Source={_path};Pooling=False;Default Timeout=10";
        AuditRegistration.Configure(builder);
        builder.Services.AddScoped<SettingsImport>();
        builder.Services.AddScoped<DraftCleanupJob>();
        _app = builder.Build();

        using var scope = _app.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<ConfigDbContext>().Database.EnsureCreated();
    }

    [Fact]
    public async Task Import_RecordsOneEventPerChangedSetting_WithoutSecretValues()
    {
        await using var scope = _app.Services.CreateAsyncScope();
        var import = scope.ServiceProvider.GetRequiredService<SettingsImport>();

        var result = await import.ImportAsync([new SettingLine("ui.theme", "dark"), new SettingLine("db.password", "hunter2")], default);

        result.Should().BeRight().Which.Should().Be(2);
        var records = Read(db => db.AuditRecords().ToList());
        records.Should().HaveCount(2).And.OnlyContain(r => r.Operation == "configuration.import" && r.Outcome == AuditOutcome.Succeeded);
        records.Select(r => r.Details).Should().NotContain(d => d != null && d.Contains("hunter2"));
        records.Single(r => r.Target == "ui.theme").Details.Should().Contain("dark");
    }

    [Fact]
    public async Task ASettingSavedOutsideAnAuditedOperation_IsRejectedBeforeSql()
    {
        await using var scope = _app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ConfigDbContext>();
        db.Settings.Add(new Setting { Key = "x", Value = "1" });

        var save = async () => await db.SaveChangesAsync();

        await save.Should().ThrowAsync<AuditOperationRequiredException>();
    }

    [Fact]
    public async Task ExpiredDraftCleanup_IsTheOneAdmittedWriteOutsideAnOperation()
    {
        {
            using var connection = new SqliteConnection($"Data Source={_path};Pooling=False");
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "INSERT INTO \"SettingDrafts\" (\"Id\", \"Key\", \"Value\", \"ExpiresAt\") VALUES ($id, 'k', 'v', '2000-01-01 00:00:00+00:00')";
            command.Parameters.AddWithValue("$id", Guid.NewGuid().ToString().ToUpperInvariant());
            command.ExecuteNonQuery();
        }

        // SQLite cannot translate DateTimeOffset comparisons, so the job's own query is not run here; the save it ends with is.
        await using var scope = _app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ConfigDbContext>();
        var expired = db.SettingDrafts.AsEnumerable().Where(d => d.ExpiresAt < DateTimeOffset.UtcNow).ToList();
        expired.Should().ContainSingle();
        db.SettingDrafts.RemoveRange(expired);

        (await db.SaveChangesAsync()).Should().Be(1);
        Read(c => c.AuditRecords().Count()).Should().Be(0);

        db.SettingDrafts.Add(new SettingDraft { Id = Guid.NewGuid(), Key = "k2", Value = "v", ExpiresAt = DateTimeOffset.UtcNow.AddDays(1) });
        var rejected = async () => await db.SaveChangesAsync();
        await rejected.Should().ThrowAsync<AuditOperationRequiredException>("only deleting expired drafts is exempt");
    }

    private T Read<T>(Func<ConfigDbContext, T> read)
    {
        using var scope = _app.Services.CreateScope();
        return read(scope.ServiceProvider.GetRequiredService<ConfigDbContext>());
    }

    public async ValueTask DisposeAsync()
    {
        await _app.DisposeAsync();
        SqliteConnection.ClearAllPools();
        try { File.Delete(_path); } catch (IOException) { }
    }
}
