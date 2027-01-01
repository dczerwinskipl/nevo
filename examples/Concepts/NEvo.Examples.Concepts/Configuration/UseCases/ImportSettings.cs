using LanguageExt;
using NEvo.Audit;
using Shop.Configuration.Domain;
using Shop.Configuration.Persistence;
using static LanguageExt.Prelude;

namespace Shop.Configuration.UseCases;

// Direct use, without Messaging: an import job.
public sealed record SettingLine(string Key, string Value);

public sealed class SettingsImport(IAuditedExecutor audited, ConfigDbContext db)
{
    // One audited operation, one transaction: every changed Setting gets its automatic event; any Left rolls back and is
    // recorded as Failed after the rollback.
    public Task<Either<Exception, int>> ImportAsync(IReadOnlyList<SettingLine> lines, CancellationToken ct) =>
        audited.ExecuteAsync("configuration.import", async token =>
        {
            foreach (var line in lines)
            {
                var existing = await db.Settings.FindAsync([line.Key], token);
                if (existing is null)
                    db.Settings.Add(new Setting { Key = line.Key, Value = line.Value });
                else
                    existing.Value = line.Value;
            }
            return Right<Exception, int>(lines.Count);
        }, ct);
}
