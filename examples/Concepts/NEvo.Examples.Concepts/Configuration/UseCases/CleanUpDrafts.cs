using Microsoft.EntityFrameworkCore;
using Shop.Configuration.Persistence;

namespace Shop.Configuration.UseCases;

public sealed class DraftCleanupJob(ConfigDbContext db, TimeProvider time)
{
    public async Task<int> RunAsync(CancellationToken ct)
    {
        var now = time.GetUtcNow();
        var expired = await db.SettingDrafts.Where(d => d.ExpiresAt < now).ToListAsync(ct);
        db.SettingDrafts.RemoveRange(expired);
        return await db.SaveChangesAsync(ct);                            // admitted by ExpiredDraftCleanup; no audit record
    }
}
