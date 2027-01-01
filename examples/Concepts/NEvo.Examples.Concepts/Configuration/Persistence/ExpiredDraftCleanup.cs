using Microsoft.EntityFrameworkCore;
using NEvo.Audit.EntityFramework;
using Shop.Configuration.Domain;

namespace Shop.Configuration.Persistence;

// A permitted maintenance path outside audited operations, which the store otherwise requires: a write exemption.
public sealed class ExpiredDraftCleanup(TimeProvider time) : IAuditWriteExemption
{
    // Consulted only when no audited operation is open; it can never admit audit rows or recorded types (Setting, FeatureFlag).
    // Every pending change of the save must qualify, otherwise the whole save is rejected before SQL.
    public bool AllowsSave(AuditSaveRequest request) =>
        request.Changes.All(e => e.State == EntityState.Deleted && e.Entity is SettingDraft d && d.ExpiresAt < time.GetUtcNow());

    public bool AllowsCommand(AuditCommandRequest request) => false;     // no bulk DML outside audited operations
}
