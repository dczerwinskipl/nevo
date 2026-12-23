using NEvo.Authorization.Extensibility;

namespace NEvo.Authorization;

/// <summary>
/// Access provider over roles defined in code or configuration. Assignments are keyed by principal
/// and/or by claim value. Claim-based assignments describe the actor only, so they remove
/// <see cref="AccessProviderCapabilities.SubjectResolution"/>.
/// </summary>
public sealed class LocalRoleAccessProvider : IAccessProvider
{
    private readonly LocalRolesDefinition _definition;

    internal LocalRoleAccessProvider(LocalRolesDefinition definition) => _definition = definition;

    public AccessProviderCapabilities Capabilities => _definition.ClaimSources.Count == 0
        ? AccessProviderCapabilities.Grants | AccessProviderCapabilities.SubjectResolution
        : AccessProviderCapabilities.Grants;

    public Task<Either<Exception, AccessSource>> ResolveAsync(AccessRequest request, CancellationToken cancellationToken)
    {
        var identity = request.Identity;
        var isDelegated = identity.Subject.Match(subject => subject != identity.Actor, () => false);

        if (isDelegated && !Capabilities.HasFlag(AccessProviderCapabilities.SubjectResolution))
        {
            Either<Exception, AccessSource> failure = new AccessResolutionException(
                AccessResolutionFailure.SubjectResolutionNotSupported,
                "The local role provider cannot resolve access for a subject other than the actor.");
            return Task.FromResult(failure);
        }

        return Task.FromResult<Either<Exception, AccessSource>>(Resolve(identity, isDelegated));
    }

    internal AccessSource Resolve(ExecutionIdentity identity, bool isDelegated)
    {
        var effective = identity.Effective;
        var assignments = new List<RoleAssignment>();
        var index = 0;

        foreach (var assignment in _definition.Assignments.Where(a => a.Principal == effective))
            assignments.Add(new RoleAssignment($"local:{effective.ToKey()}:{assignment.RoleId}:{index++}", assignment.RoleId, assignment.Scope, assignment.Restrictions));

        if (!isDelegated && identity.ActorClaims is { } claims)
        {
            var known = _definition.Roles.Select(r => r.RoleId).ToHashSet(StringComparer.Ordinal);
            foreach (var source in _definition.ClaimSources)
            {
                foreach (var value in claims.FindAll(source.ClaimType).Select(c => c.Value).Distinct(StringComparer.Ordinal))
                {
                    var assignment = ClaimAssignment(source, value, known, _definition.Roles);
                    if (assignment is not null)
                        assignments.Add(assignment);
                }
            }
        }

        var grants = _definition.Grants
            .Where(g => g.Principal == effective)
            .Select(g => new Grant(g.Permission, g.Constraints, new GrantProvenance("local-grant", null, null)))
            .ToList();

        return new AccessSource(_definition.Roles, assignments, grants, null);
    }

    /// <summary>One assignment per claim value: a role and its own scope. Anything unknown or malformed gives none (fail closed).</summary>
    private static RoleAssignment? ClaimAssignment(ClaimAssignmentSource source, string value, System.Collections.Generic.HashSet<string> knownRoles, IReadOnlyList<RoleDefinition> roles)
    {
        var assignmentId = $"claim:{source.ClaimType}:{value}";
        switch (source.Mode)
        {
            case ClaimAssignmentMode.Unscoped:
                return knownRoles.Contains(value) ? new RoleAssignment(assignmentId, value, NoScope, NoRestrictions) : null;
            case ClaimAssignmentMode.ConfiguredScope:
                return knownRoles.Contains(value) ? Configured(assignmentId, value, source.Configured!, roles) : null;
            case ClaimAssignmentMode.ScopedValue:
            {
                if (!ScopedClaimValue.TryParse(value, out var roleId, out var scope, out var restrictions) || !knownRoles.Contains(roleId))
                    return null;

                // A restriction on a permission the role does not grant (a typo, say) would otherwise be dropped silently and the
                // permission would get the whole scope: wider than the claim states. The value contributes nothing instead.
                var granted = roles.Where(r => r.RoleId == roleId).SelectMany(r => r.Permissions).ToHashSet();
                return restrictions.Keys.All(granted.Contains) ? new RoleAssignment(assignmentId, roleId, scope, restrictions) : null;
            }
            default:
                return null;
        }
    }

    /// <summary>One configuration serves every role of the claim type: each role gets the restrictions of what it grants.</summary>
    private static RoleAssignment Configured(string assignmentId, string roleId, AssignmentBuilder configured, IReadOnlyList<RoleDefinition> roles)
    {
        var granted = roles.Where(r => r.RoleId == roleId).SelectMany(r => r.Permissions).ToHashSet();
        var restrictions = configured.RestrictionConstraints.Where(r => granted.Contains(r.Key)).ToDictionary(r => r.Key, r => r.Value);
        return new RoleAssignment(assignmentId, roleId, configured.ScopeConstraints, restrictions);
    }

    private static readonly IReadOnlyDictionary<string, ScopeConstraint> NoScope = new Dictionary<string, ScopeConstraint>();

    private static readonly IReadOnlyDictionary<PermissionId, IReadOnlyDictionary<string, ScopeConstraint>> NoRestrictions
        = new Dictionary<PermissionId, IReadOnlyDictionary<string, ScopeConstraint>>();

    /// <summary>Everything that does not depend on a request: used to validate configuration at startup.</summary>
    internal AccessSource StaticSource()
    {
        var index = 0;
        var assignments = _definition.Assignments
            .Select(a => new RoleAssignment($"local:{a.Principal.ToKey()}:{a.RoleId}:{index++}", a.RoleId, a.Scope, a.Restrictions))
            .ToList();
        var grants = _definition.Grants
            .Select(g => new Grant(g.Permission, g.Constraints, new GrantProvenance("local-grant", null, null)))
            .ToList();
        // Claim assignments may name any defined role: validate the shape each claim type gives them. Scoped claim values carry
        // their scope at request time, so there is no static shape to validate for them.
        foreach (var source in _definition.ClaimSources.Where(s => s.Mode is ClaimAssignmentMode.Unscoped or ClaimAssignmentMode.ConfiguredScope))
        {
            foreach (var role in _definition.Roles)
            {
                assignments.Add(source.Mode == ClaimAssignmentMode.ConfiguredScope
                    ? Configured($"claim:*:{role.RoleId}", role.RoleId, source.Configured!, _definition.Roles)
                    : new RoleAssignment($"claim:*:{role.RoleId}", role.RoleId, NoScope, NoRestrictions));
            }
        }

        return new AccessSource(_definition.Roles, assignments, grants, null);
    }
}

/// <summary>Parser of the <c>roleId[;dimension=v1,v2][;permission.id:dimension=v1,v2]</c> claim value format.</summary>
internal static class ScopedClaimValue
{
    public static bool TryParse(
        string value,
        out string roleId,
        out IReadOnlyDictionary<string, ScopeConstraint> scope,
        out IReadOnlyDictionary<PermissionId, IReadOnlyDictionary<string, ScopeConstraint>> restrictions)
    {
        roleId = "";
        scope = new Dictionary<string, ScopeConstraint>();
        restrictions = new Dictionary<PermissionId, IReadOnlyDictionary<string, ScopeConstraint>>();

        var parts = value.Split(';');
        if (string.IsNullOrWhiteSpace(parts[0]) || parts[0] != parts[0].Trim())
            return false;

        var scopeResult = new Dictionary<string, ScopeConstraint>(StringComparer.Ordinal);
        var restrictionResult = new Dictionary<PermissionId, Dictionary<string, ScopeConstraint>>();

        foreach (var segment in parts.Skip(1))
        {
            var equals = segment.IndexOf('=');
            if (equals <= 0)
                return false;

            var target = segment[..equals];
            var constraint = ParseConstraint(segment[(equals + 1)..]);
            if (constraint is null)
                return false;

            var colon = target.IndexOf(':');
            if (colon < 0)
            {
                if (!scopeResult.TryAdd(target, constraint))
                    return false;
                continue;
            }

            var permissionText = target[..colon];
            if (!PermissionId.IsValid(permissionText))
                return false;
            var permission = PermissionId.Parse(permissionText);
            if (!restrictionResult.TryGetValue(permission, out var dimensions))
                restrictionResult[permission] = dimensions = new Dictionary<string, ScopeConstraint>(StringComparer.Ordinal);
            if (!dimensions.TryAdd(target[(colon + 1)..], constraint))
                return false;
        }

        roleId = parts[0];
        scope = scopeResult;
        restrictions = restrictionResult.ToDictionary(r => r.Key, r => (IReadOnlyDictionary<string, ScopeConstraint>)r.Value);
        return true;
    }

    private static ScopeConstraint? ParseConstraint(string text)
    {
        if (text == "*")
            return new ScopeConstraint.Unrestricted();
        if (text.Length == 0)
            return new ScopeConstraint.Values(new System.Collections.Generic.HashSet<string>(StringComparer.Ordinal));

        var items = text.Split(',');
        return items.Any(string.IsNullOrEmpty) ? null : new ScopeConstraint.Values(items.ToHashSet(StringComparer.Ordinal));
    }
}
