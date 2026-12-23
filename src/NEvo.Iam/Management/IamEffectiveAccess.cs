using Microsoft.EntityFrameworkCore;
using NEvo.Authorization;
using NEvo.Authorization.Extensibility;

namespace NEvo.Iam.Management;

/// <summary>The persisted access of one subject: the stored rows and the source composed from them.</summary>
internal sealed record SubjectAccess(StoredAccess Stored, AccessSource Source);

/// <summary>
/// The one computation of effective access in NEvo.Iam (§7c). Enforcement, inspection and anti-escalation all build their
/// <see cref="AccessSource"/> here, and <see cref="Evaluate"/> holds the only <see cref="GrantNormalizer"/> call. <c>Compose</c> is
/// the only place where NEvo.Iam may ever expand access.
/// </summary>
internal static class IamEffectiveAccess
{
    /// <summary>The persisted access of one subject, looked up by both subject columns (DEC-15).</summary>
    public static async Task<SubjectAccess> ReadSubjectAsync(IamDbContext db, string kind, string id, CancellationToken cancellationToken)
    {
        var stored = await IamAccessReader.LoadAsync(db, kind, id, cancellationToken);

        var roleIds = stored.Assignments.Select(a => a.RoleId).Distinct(StringComparer.Ordinal);
        var roles = roleIds.Select(roleId => new RoleDefinition(
            roleId,
            [.. stored.RolePermissions.Where(p => p.RoleId == roleId)
                .Select(p => ScopeJson.TryParsePermission(p.PermissionId, out var permission) ? (PermissionId?)permission : null)
                .OfType<PermissionId>()]));

        var grants = new List<Grant>();
        foreach (var row in stored.Grants)
        {
            if (ScopeJson.TryParsePermission(row.PermissionId, out var permission))
                grants.Add(new Grant(permission, ScopeJson.Deserialize(row.Constraints), DirectProvenance(row.GrantId)));
        }

        return new SubjectAccess(stored, Compose(roles, stored.Assignments.Select(OfRow), grants));
    }

    /// <summary>What a new assignment of a role would add: the role with its permissions and the assignment.</summary>
    public static AccessSource OfAssignment(RoleAssignment candidate, IReadOnlyCollection<PermissionId> rolePermissions)
        => Compose([new RoleDefinition(candidate.RoleId, [.. rolePermissions])], [candidate], []);

    /// <summary>What a new direct grant would add.</summary>
    public static AccessSource OfGrant(Grant candidate) => Compose([], [], [candidate]);

    /// <summary>What permissions added to a role would add: for every existing assignment of the role, the added permissions only.</summary>
    public static async Task<AccessSource> OfRoleAdditionsAsync(
        IamDbContext db, string roleId, IReadOnlyCollection<PermissionId> added, CancellationToken cancellationToken)
    {
        var assignments = await db.Set<RoleAssignmentEntity>().AsNoTracking().Where(a => a.RoleId == roleId).ToListAsync(cancellationToken);
        return Compose([new RoleDefinition(roleId, [.. added])], assignments.Select(OfRow), []);
    }

    /// <summary>
    /// The access without IAM management permissions, for an identity that did not prove MFA (§7f). Only enforcement applies it.
    /// Returns <paramref name="source"/> itself when it holds none.
    /// </summary>
    public static AccessSource WithoutManagement(AccessSource source, IamDefinitions definitions)
    {
        bool Management(PermissionId permission) => definitions.IsManagementPermission(permission);

        if (!source.DirectGrants.Any(g => Management(g.Permission)) && !source.Roles.Any(r => r.Permissions.Any(Management)))
            return source;

        return Compose(
            source.Roles.Select(r => r with { Permissions = [.. r.Permissions.Where(p => !Management(p))] }),
            source.Assignments,
            source.DirectGrants.Where(g => !Management(g.Permission)));
    }

    /// <summary>The only <see cref="GrantNormalizer"/> call in NEvo.Iam.</summary>
    public static NormalizationResult Evaluate(AccessSource composed, IPermissionRegistry registry)
        => GrantNormalizer.Normalize(composed, registry);

    /// <summary>The provenance of a stored direct grant: <c>direct-grant</c> with the grant id.</summary>
    public static GrantProvenance DirectProvenance(Guid grantId) => new("direct-grant", null, grantId.ToString("D"));

    private static RoleAssignment OfRow(RoleAssignmentEntity a)
        => new(a.AssignmentId.ToString("D"), a.RoleId, ScopeJson.Deserialize(a.Scope), ScopeJson.DeserializeRestrictions(a.Restrictions));

    /// <summary>Builds every <see cref="AccessSource"/>. The only place where NEvo.Iam may ever expand access.</summary>
    private static AccessSource Compose(IEnumerable<RoleDefinition> roles, IEnumerable<RoleAssignment> assignments, IEnumerable<Grant> directGrants)
        => new AccessSource([.. roles], [.. assignments], [.. directGrants], null);
}
