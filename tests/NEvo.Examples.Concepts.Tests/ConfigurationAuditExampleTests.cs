using FluentAssertions;
using FluentAssertions.LanguageExt;
using Microsoft.AspNetCore.Builder;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NEvo.Audit;
using NEvo.Audit.EntityFramework;
using Shop.Configuration.Domain;
using Shop.Configuration.Persistence;
using Shop.Configuration.UseCases;
using Shop.Hosts;
using Xunit;

namespace NEvo.Examples.Concepts.Tests;

/// <summary>The audit of the configuration tool on SQLite: its host, the direct import and the maintenance exemption.</summary>
public sealed class ConfigurationAuditExampleTests : IAsyncDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"nevo-audit-example-{Guid.NewGuid():N}.db");
    private readonly WebApplication _app;

    public ConfigurationAuditExampleTests()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Configuration["ConnectionStrings:Config"] = $"Data Source={_path};Pooling=False;Default Timeout=10";
        ConfigurationHost.Configure(builder);
        builder.Services.AddScoped<SettingsImport>();
        builder.Services.AddScoped<DraftCleanupJob>();
        _app = builder.Build();

        using var scope = _app.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<ConfigDbContext>().Database.EnsureCreated();
    }

    [Fact]
    public async Task Import_TwoSettingsOneSecret_RecordsOneEventEachWithoutTheSecretValue()
    {
        // Arrange
        await using var scope = _app.Services.CreateAsyncScope();
        var import = scope.ServiceProvider.GetRequiredService<SettingsImport>();


        // Act
        var result = await import.ImportAsync([new SettingLine("ui.theme", "dark"), new SettingLine("db.password", "hunter2")], default);

        // Assert
        result.Should().BeRight().Which.Should().Be(2);
        var records = Read(db => db.AuditRecords().ToList());
        records.Should().HaveCount(2).And.OnlyContain(r => r.Operation == "configuration.import" && r.Outcome == AuditOutcome.Succeeded);
        records.Select(r => r.Details).Should().NotContain(d => d != null && d.Contains("hunter2"));
        records.Single(r => r.Target == "ui.theme").Details.Should().Contain("dark");
    }

    [Fact]
    public async Task SaveChanges_SettingOutsideAnAuditedOperation_IsRejected()
    {
        // Arrange
        await using var scope = _app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ConfigDbContext>();
        db.Settings.Add(new Setting { Key = "x", Value = "1" });


        // Act
        var save = async () => await db.SaveChangesAsync();

        // Assert
        await save.Should().ThrowAsync<AuditOperationRequiredException>();
    }

    [Fact]
    public async Task SaveChanges_DeletingExpiredDraftsOutsideAnOperation_IsAdmittedWithoutARecord()
    {
        // Arrange: SQLite cannot translate DateTimeOffset comparisons, so the job's own query is not run here; its save is.
        InsertExpiredDraft();
        await using var scope = _app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ConfigDbContext>();
        var expired = db.SettingDrafts.AsEnumerable().Where(d => d.ExpiresAt < DateTimeOffset.UtcNow).ToList();
        db.SettingDrafts.RemoveRange(expired);

        // Act
        var saved = await db.SaveChangesAsync();

        // Assert
        saved.Should().Be(1);
        Read(c => c.AuditRecords().Count()).Should().Be(0);
    }

    [Fact]
    public async Task SaveChanges_AddingADraftOutsideAnOperation_IsRejected()
    {
        // Arrange
        await using var scope = _app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ConfigDbContext>();
        db.SettingDrafts.Add(new SettingDraft { Id = Guid.NewGuid(), Key = "k2", Value = "v", ExpiresAt = DateTimeOffset.UtcNow.AddDays(1) });

        // Act
        var save = async () => await db.SaveChangesAsync();

        // Assert
        await save.Should().ThrowAsync<AuditOperationRequiredException>("only deleting expired drafts is exempt");
    }

    private void InsertExpiredDraft()
    {
        using var connection = new SqliteConnection($"Data Source={_path};Pooling=False");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "INSERT INTO \"SettingDrafts\" (\"Id\", \"Key\", \"Value\", \"ExpiresAt\") VALUES ($id, 'k', 'v', '2000-01-01 00:00:00+00:00')";
        command.Parameters.AddWithValue("$id", Guid.NewGuid().ToString().ToUpperInvariant());
        command.ExecuteNonQuery();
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
