using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace NEvo.Audit.EntityFramework.Tests;

/// <summary>A one-shot maintenance permit: consumed by the first command it allows; saves are allowed while a permit is open.</summary>
public sealed class TestMaintenanceExemption : IAuditWriteExemption
{
    private int _commandPermits;

    public bool SavesAllowed { get; set; }

    public int Consulted { get; private set; }

    public void PermitOneCommand() => Interlocked.Exchange(ref _commandPermits, 1);

    public bool AllowsSave(AuditSaveRequest request)
    {
        Consulted++;
        return SavesAllowed && request.Changes.All(c => c.Entity is FeatureFlag);
    }

    public bool AllowsCommand(AuditCommandRequest request)
    {
        Consulted++;
        return Interlocked.Exchange(ref _commandPermits, 0) == 1;
    }
}

/// <summary>A21: exemptions compose with RequireAuditedOperation and are consulted last, per execution.</summary>
public sealed class ExemptionTests
{
    private static ConfigHost Host(TestMaintenanceExemption exemption)
    {
        var host = new ConfigHost();
        host.Services.AddSingleton(exemption);
        return host.WithAudit(log => log.RequireAuditedOperation().AllowOutsideOperation<TestMaintenanceExemption>()).Build();
    }

    [Fact]
    public async Task ACommandPermit_IsConsumedByExactlyOneExecution()
    {
        var exemption = new TestMaintenanceExemption();
        await using var host = Host(exemption);
        await using var scope = host.Scope();
        var db = scope.ServiceProvider.GetRequiredService<ConfigDbContext>();

        var refused = async () => await db.FeatureFlags.ExecuteDeleteAsync();
        await refused.Should().ThrowAsync<AuditOperationRequiredException>();

        exemption.PermitOneCommand();
        await db.FeatureFlags.ExecuteDeleteAsync();

        var again = async () => await db.FeatureFlags.ExecuteDeleteAsync();
        await again.Should().ThrowAsync<AuditOperationRequiredException>();
    }

    [Fact]
    public async Task ASaveExemption_AdmitsOnlyWhatItAllows()
    {
        var exemption = new TestMaintenanceExemption { SavesAllowed = true };
        await using var host = Host(exemption);
        await using var scope = host.Scope();
        var db = scope.ServiceProvider.GetRequiredService<ConfigDbContext>();

        db.FeatureFlags.Add(new FeatureFlag { Name = "beta" });
        await db.SaveChangesAsync();
        host.Read(c => c.FeatureFlags.Count()).Should().Be(1);

        db.Settings.Add(new Setting { Name = "x" });
        var refused = async () => await db.SaveChangesAsync();
        await refused.Should().ThrowAsync<AuditOperationRequiredException>();
    }

    [Fact]
    public async Task AnExemption_NeverLiftsTheAppendOnlyOrAuditOnlyRows()
    {
        var exemption = new TestMaintenanceExemption { SavesAllowed = true };
        exemption.PermitOneCommand();
        await using var host = Host(exemption);
        await using var scope = host.Scope();
        var db = scope.ServiceProvider.GetRequiredService<ConfigDbContext>();

        var bulk = async () => await db.AuditRecords().ExecuteDeleteAsync();
        await bulk.Should().ThrowAsync<AuditConfigurationException>();

        AuditContextState.Of(db).AuditOnly = true;
        var audit = async () => await db.FeatureFlags.ExecuteDeleteAsync();
        await audit.Should().ThrowAsync<AuditConfigurationException>();
    }
}
