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

    /// <summary>The principal holds no effective grant beyond the actor's own (§7a, §7c); otherwise the denial.</summary>
    public async Task<Exception?> EnsureManageableAsync(string kind, string id, CancellationToken cancellationToken)
    {
        var access = await IamEffectiveAccess.ReadSubjectAsync(_db, kind, id, cancellationToken);
        var grants = IamEffectiveAccess.Evaluate(access.Source, _registry).Grants;
        return await _guard.EnsureGrantsCoveredAsync(grants, cancellationToken);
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

        var holders = await _db.Set<RoleAssignmentEntity>().AsNoTracking()
            .Where(a => a.RoleId == role.RoleId)
            .Select(a => new { a.SubjectKind, a.SubjectId })
            .ToListAsync(cancellationToken);
        if (!holders.Any(h => h.SubjectKind == kind && h.SubjectId == id))
            return Unit.Default;

        var users = holders.Where(h => h.SubjectKind == User && !(kind == User && h.SubjectId == id)).Select(h => h.SubjectId).ToArray();
        var clients = holders.Where(h => h.SubjectKind == Service && !(kind == Service && h.SubjectId == id)).Select(h => h.SubjectId).ToArray();
        var remains = await _db.Set<IamUser>().AsNoTracking().AnyAsync(u => users.Contains(u.Id) && !u.IsDeactivated, cancellationToken)
                      || await _db.Set<OpenIddictEntityFrameworkCoreApplication>().AsNoTracking()
                          .AnyAsync(a => clients.Contains(a.ClientId!), cancellationToken);
        if (!remains)
            return IamValidation.Invalid($"'{kind}:{id}' is the last holder of '{role.RoleId}'; assign the role to another one first.");

        return await RoleRevision.AdvanceAsync(_db, role, cancellationToken);
    }
}
