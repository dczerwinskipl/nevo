using Microsoft.EntityFrameworkCore;
using NEvo.Authorization;
using NEvo.Authorization.Extensibility;
using NEvo.Core;
using NEvo.Iam.Management;

namespace NEvo.Iam.Features;

/// <summary>
/// Resolves permission ids named by a command against this host's registry and the catalog (DEC-03, DEC-04). Scoped: it reads
/// through the command's enlisted <see cref="IamDbContext"/>.
/// </summary>
internal sealed class CatalogPermissions(IamDbContext db, IPermissionRegistry registry)
{
    private readonly IamDbContext _db = Check.Null(db);
    private readonly IPermissionRegistry _registry = Check.Null(registry);

    /// <summary>Each id well formed, registered in this host and active in the catalog (not <c>Missing</c>); duplicates are ignored.</summary>
    public Task<Either<Exception, IReadOnlyList<PermissionDescriptor>>> ResolveAsync(IReadOnlyList<string>? ids, CancellationToken cancellationToken)
        => ResolveAsync(ids, "Permission", cancellationToken);

    /// <summary>
    /// The stored permissions of a role, resolved by the rule of <see cref="ResolveAsync(IReadOnlyList{string}?, CancellationToken)"/>.
    /// Fails closed: a stored id that is malformed, not registered in this host or not active in the catalog is a validation
    /// failure naming the id, never skipped. Otherwise the anti-escalation check would not see the grants that permission gives,
    /// and a host that does not register it could hand it out (DEC-17).
    /// </summary>
    public async Task<Either<Exception, IReadOnlyList<PermissionDescriptor>>> OfRoleAsync(string roleId, CancellationToken cancellationToken)
    {
        var ids = await _db.Set<RolePermission>().AsNoTracking().Where(p => p.RoleId == roleId).Select(p => p.PermissionId).ToListAsync(cancellationToken);
        return await ResolveAsync(ids, $"Permission of role '{roleId}'", cancellationToken);
    }

    private async Task<Either<Exception, IReadOnlyList<PermissionDescriptor>>> ResolveAsync(
        IReadOnlyList<string>? ids, string what, CancellationToken cancellationToken)
    {
        var distinct = (ids ?? []).Distinct(StringComparer.Ordinal).ToArray();
        var resolved = new List<PermissionDescriptor>();
        foreach (var raw in distinct)
        {
            if (raw is null || !ScopeJson.TryParsePermission(raw, out var id))
                return IamValidation.Invalid(raw is null ? $"{what}: a permission id is missing." : $"{what} '{raw}' is malformed.");
            if (_registry.Find(id).IfNoneUnsafe((PermissionDescriptor?)null) is not { } descriptor)
                return IamValidation.Invalid($"{what} '{raw}' is not registered in this host.");
            resolved.Add(descriptor);
        }

        var active = await _db.Set<CatalogPermission>().AsNoTracking()
            .Where(p => distinct.Contains(p.PermissionId) && p.Status == CatalogStatus.Active)
            .Select(p => p.PermissionId)
            .ToListAsync(cancellationToken);
        if (distinct.FirstOrDefault(id => !active.Contains(id)) is { } inactive)
            return IamValidation.Invalid($"{what} '{inactive}' is not an active catalog permission.");

        return resolved;
    }
}
