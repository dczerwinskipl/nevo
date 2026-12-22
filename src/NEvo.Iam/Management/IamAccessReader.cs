using Microsoft.EntityFrameworkCore;
using NEvo.Authorization;
using NEvo.Authorization.Extensibility;

namespace NEvo.Iam.Management;

/// <summary>The stored access of one subject, looked up by both subject columns (DEC-15).</summary>
internal sealed record StoredAccess(
    IReadOnlyList<RoleAssignmentEntity> Assignments,
    IReadOnlyList<DirectGrantEntity> Grants,
    IReadOnlyList<RolePermission> RolePermissions)
{
    /// <summary>The raw provider input: roles, assignments and direct grants (provenance <c>direct-grant</c> with the grant id).</summary>
    public AccessSource ToSource()
    {
        var roles = Assignments.Select(a => a.RoleId).Distinct(StringComparer.Ordinal)
            .Select(roleId => new RoleDefinition(
                roleId,
                RolePermissions.Where(p => p.RoleId == roleId)
                    .Select(p => ScopeJson.TryParsePermission(p.PermissionId, out var id) ? (PermissionId?)id : null)
                    .OfType<PermissionId>()
                    .ToArray()))
            .ToArray();

        var assignments = Assignments
            .Select(a => new RoleAssignment(a.AssignmentId.ToString("D"), a.RoleId, ScopeJson.Deserialize(a.Scope), ScopeJson.DeserializeRestrictions(a.Restrictions)))
            .ToArray();

        var grants = new List<Grant>();
        foreach (var row in Grants)
        {
            if (ScopeJson.TryParsePermission(row.PermissionId, out var permission))
                grants.Add(new Grant(permission, ScopeJson.Deserialize(row.Constraints), new GrantProvenance("direct-grant", null, row.GrantId.ToString("D"))));
        }

        return new AccessSource(roles, assignments, grants, null);
    }
}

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
