using Microsoft.EntityFrameworkCore;
using NEvo.Authorization;
using NEvo.Authorization.Extensibility;
using NEvo.Core;
using NEvo.Iam.Features;
using NEvo.Iam.Management;
using OpenIddict.EntityFrameworkCore.Models;

namespace NEvo.Iam.Identity.Features;

/// <summary>
/// The checks of an operation on a principal (an account, or a client as <c>service:&lt;clientId&gt;</c>): anti-escalation and the
/// last holder of <c>iam-administrator</c>. Scoped, on the operation's own <see cref="IamDbContext"/>.
/// </summary>
internal sealed class PrincipalGuard(IamDbContext db, AntiEscalationGuard guard, IPermissionRegistry registry)
{
    public const string User = "user";
    public const string Service = "service";

    private readonly IamDbContext _db = Check.Null(db);
    private readonly AntiEscalationGuard _guard = Check.Null(guard);
    private readonly IPermissionRegistry _registry = Check.Null(registry);

    /// <summary>
    /// The principal holds no effective grant beyond the actor's own (§7a, §7c); otherwise the denial. Fails closed: a stored
    /// permission this host does not register (another host's, on the same database) gives no grant here, so nothing could say
    /// that the actor covers it.
    /// </summary>
    public async Task<Exception?> EnsureManageableAsync(string kind, string id, CancellationToken cancellationToken)
    {
        var access = await IamEffectiveAccess.ReadSubjectAsync(_db, kind, id, cancellationToken);
        var evaluated = IamEffectiveAccess.Evaluate(access.Source, _registry);
        if (evaluated.Diagnostics.Any(d => d.Kind == GrantDiagnosticKind.UnknownPermission))
            return new PermissionDeniedException(Unregistered(access.Source));
        return await _guard.EnsureGrantsCoveredAsync(evaluated.Grants, cancellationToken);
    }

    /// <summary>
    /// Call before the principal stops being usable. When it holds <c>iam-administrator</c>, another usable holder must remain
    /// (an active account, or a registered client), and the role's revision is advanced, so that two such operations running at
    /// once cannot both succeed (§7d). The caller has no pending change.
    /// </summary>
    public async Task<Either<Exception, Unit>> EnsureNotLastAdministratorAsync(string kind, string id, CancellationToken cancellationToken)
    {
        // The role before its assignments (§7d).
        var role = await RoleRevision.ReadAsync(_db, IamDefinitions.AdministratorTemplateId, cancellationToken);
        if (role is null)
            return Unit.Default;

        // Subject ids are compared by the database, never in memory: its collation decides who holds the role, as for enforcement.
        var assignments = _db.Set<RoleAssignmentEntity>().AsNoTracking().Where(a => a.RoleId == role.RoleId);
        if (!await assignments.AnyAsync(a => a.SubjectKind == kind && a.SubjectId == id, cancellationToken))
            return Unit.Default;

        var others = assignments.Where(a => !(a.SubjectKind == kind && a.SubjectId == id));
        var remains = await _db.Set<IamUser>().AsNoTracking()
                          .AnyAsync(u => !u.IsDeactivated && others.Any(a => a.SubjectKind == User && a.SubjectId == u.Id), cancellationToken)
                      || await _db.Set<OpenIddictEntityFrameworkCoreApplication>().AsNoTracking()
                          .AnyAsync(c => others.Any(a => a.SubjectKind == Service && a.SubjectId == c.ClientId), cancellationToken);
        if (!remains)
            return IamValidation.Invalid($"'{kind}:{id}' is the last holder of '{role.RoleId}'; assign the role to another one first.");

        return await RoleRevision.AdvanceAsync(_db, role, cancellationToken);
    }

    // Names the permission of the denial; the composed source holds only the principal's own roles and direct grants.
    private PermissionId Unregistered(AccessSource source)
        => source.DirectGrants.Select(g => g.Permission)
            .Concat(source.Roles.SelectMany(r => r.Permissions))
            .First(p => _registry.Find(p).IsNone);
}
