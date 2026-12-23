using Microsoft.EntityFrameworkCore;
using NEvo.Iam.Management;

namespace NEvo.Iam.Features;

/// <summary>
/// The role concurrency boundary (architecture §7d, DEC-25). A role's effective grants depend on its permissions and on its
/// assignments, so every operation that changes either one reads the role with <see cref="ReadAsync"/> <b>before</b> anything
/// derived from it, validates, and calls <see cref="AdvanceAsync"/> before it adds any other change. When another participant
/// committed in between, the advance finds no row and the operation fails with <see cref="IamConcurrencyConflictException"/>.
/// The protocol needs <c>READ COMMITTED</c> or stronger. The role tables are never written with bulk DML, which would bypass it.
/// </summary>
internal static class RoleRevision
{
    /// <summary>The role, tracked, with its current revision; null when it does not exist.</summary>
    public static async Task<RoleEntity?> ReadAsync(IamDbContext db, string roleId, CancellationToken cancellationToken)
    {
        // A query returns an already tracked instance as it was, and a nested operation may have advanced the role since.
        if (db.ChangeTracker.Entries<RoleEntity>().FirstOrDefault(e => e.Entity.RoleId == roleId) is { } tracked)
        {
            await tracked.ReloadAsync(cancellationToken);
            return tracked.State == EntityState.Detached ? null : tracked.Entity;
        }

        return await db.Set<RoleEntity>().FirstOrDefaultAsync(r => r.RoleId == roleId, cancellationToken);
    }

    /// <summary>
    /// Increments the revision of a role returned by <see cref="ReadAsync"/> and saves it, inside the caller's transaction. The
    /// caller has no other pending change, so the conflict is found before any insert.
    /// </summary>
    public static async Task<Either<Exception, Unit>> AdvanceAsync(IamDbContext db, RoleEntity role, CancellationToken cancellationToken)
    {
        role.Revision++;
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException exception) when (exception.Entries.Any(e => ReferenceEquals(e.Entity, role)))
        {
            db.Entry(role).State = EntityState.Detached;
            return new IamConcurrencyConflictException(role.RoleId, exception);
        }

        return Unit.Default;
    }
}
