using Microsoft.Extensions.DependencyInjection;

namespace NEvo.Audit.EntityFramework.Tests;

/// <summary>Real version conflicts on SQLite in direct execution with <see cref="IAuditedExecutor"/>.</summary>
public sealed class ConcurrencyConflictTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task ALostConflict_HasTheConflictReason(bool savedByTheWork, bool withAuditRows)
    {
        await using var host = new ConfigHost().WithAudit().Build();
        await using var scope = host.Scope();
        var db = scope.ServiceProvider.GetRequiredService<ConfigDbContext>();
        var log = scope.ServiceProvider.GetRequiredService<IAuditLog>();

        var result = await scope.ServiceProvider.GetRequiredService<IAuditedExecutor>().ExecuteAsync<Unit>("change", async token =>
        {
            db.ChangeStaleRow();
            if (withAuditRows)
                log.Record(new AuditEvent("row.changed"));
            if (savedByTheWork)
                await db.SaveChangesAsync(token);
            return Unit.Default;
        });

        result.IsLeft.Should().BeTrue();
        var failure = host.Failures().Should().ContainSingle().Subject;
        failure.ReasonCode.Should().Be("concurrency-conflict");
        failure.Details.Should().Contain("\"error\":\"DbUpdateConcurrencyException\"");
    }
}
