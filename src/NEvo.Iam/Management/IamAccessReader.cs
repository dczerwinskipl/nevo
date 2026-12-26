using Microsoft.EntityFrameworkCore;
using NEvo.Authorization;
using NEvo.Authorization.Extensibility;

namespace NEvo.Iam.Management;

/// <summary>The stored access of one subject, looked up by both subject columns (DEC-15).</summary>
internal sealed record StoredAccess(
    IReadOnlyList<RoleAssignmentEntity> Assignments,
    IReadOnlyList<DirectGrantEntity> Grants,
    IReadOnlyList<RolePermission> RolePermissions);

internal static class IamAccessReader
{
    public static async Task<StoredAccess> LoadAsync(IamDbContext db, string kind, string id, CancellationToken cancellationToken)
    {
        var assignments = await db.Set<RoleAssignmentEntity>().AsNoTracking()
            .Where(a => a.SubjectKind == kind && a.SubjectId == id)
            .ToListAsync(cancellationToken);
        var grants = await db.Set<DirectGrantEntity>().AsNoTracking()
            .Where(g => g.SubjectKind == kind && g.SubjectId == id)
            .ToListAsync(cancellationToken);

        var roleIds = assignments.Select(a => a.RoleId).Distinct(StringComparer.Ordinal).ToArray();
        var rolePermissions = roleIds.Length == 0
            ? []
            : await db.Set<RolePermission>().AsNoTracking().Where(p => roleIds.Contains(p.RoleId)).ToListAsync(cancellationToken);

        return new StoredAccess(assignments, grants, rolePermissions);
    }
}
