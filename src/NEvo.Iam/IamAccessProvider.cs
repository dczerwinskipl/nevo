using Microsoft.EntityFrameworkCore;
using NEvo.Authorization;
using NEvo.Authorization.Extensibility;
using NEvo.Core;
using NEvo.Iam.Management;

namespace NEvo.Iam;

/// <summary>
/// The access provider backed by the IAM store (<c>Grants | SubjectResolution</c>). It reads through its own read-only
/// <see cref="IamDbContext"/> instance from <see cref="IDbContextFactory{TContext}"/>: no tracking, never written and not enlisted in
/// any coordinator transaction, so resolving access inside a business-store transaction never causes cross-store enlistment (§3a).
/// It looks up by both subject columns and returns raw roles, assignments and direct grants for the framework's
/// <see cref="GrantNormalizer"/>. A store failure is a <c>Left</c>, never an empty <c>Right</c>.
/// </summary>
public sealed class IamAccessProvider(IDbContextFactory<IamDbContext> contexts) : IAccessProvider
{
    private readonly IDbContextFactory<IamDbContext> _contexts = Check.Null(contexts);

    public AccessProviderCapabilities Capabilities => AccessProviderCapabilities.Grants | AccessProviderCapabilities.SubjectResolution;

    public async Task<Either<Exception, AccessSource>> ResolveAsync(AccessRequest request, CancellationToken cancellationToken)
    {
        try
        {
            Check.Null(request);
            var subject = request.Identity.Effective;
            var kind = SubjectKinds.Of(subject.Kind);

            await using var db = await _contexts.CreateDbContextAsync(cancellationToken);
            db.ChangeTracker.QueryTrackingBehavior = QueryTrackingBehavior.NoTracking;

            var assignmentRows = await db.Set<RoleAssignmentEntity>()
                .Where(a => a.SubjectKind == kind && a.SubjectId == subject.Id)
                .ToListAsync(cancellationToken);
            var grantRows = await db.Set<DirectGrantEntity>()
                .Where(g => g.SubjectKind == kind && g.SubjectId == subject.Id)
                .ToListAsync(cancellationToken);

            var roleIds = assignmentRows.Select(a => a.RoleId).Distinct().ToArray();
            var rolePermissions = roleIds.Length == 0
                ? []
                : await db.Set<RolePermission>().Where(p => roleIds.Contains(p.RoleId)).ToListAsync(cancellationToken);

            var roles = roleIds
                .Select(roleId => new RoleDefinition(
                    roleId,
                    rolePermissions.Where(p => p.RoleId == roleId)
                        .Select(p => ScopeJson.TryParsePermission(p.PermissionId, out var id) ? (PermissionId?)id : null)
                        .OfType<PermissionId>()
                        .ToArray()))
                .ToArray();

            var assignments = assignmentRows
                .Select(a => new RoleAssignment(
                    a.AssignmentId.ToString("D"),
                    a.RoleId,
                    ScopeJson.Deserialize(a.Scope),
                    ScopeJson.DeserializeRestrictions(a.Restrictions)))
                .ToArray();

            var grants = new List<Grant>();
            foreach (var row in grantRows)
            {
                if (!ScopeJson.TryParsePermission(row.PermissionId, out var permission))
                    continue;
                grants.Add(new Grant(permission, ScopeJson.Deserialize(row.Constraints), new GrantProvenance("direct-grant", null, row.GrantId.ToString("D"))));
            }

            return new AccessSource(roles, assignments, grants, null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            return exception;
        }
    }
}

/// <summary>The canonical lowercase subject kind stored in <c>SubjectKind</c> (architecture §1a).</summary>
internal static class SubjectKinds
{
    public static string Of(PrincipalKind kind) => kind switch
    {
        PrincipalKind.User => "user",
        PrincipalKind.Service => "service",
        _ => "system"
    };
}
