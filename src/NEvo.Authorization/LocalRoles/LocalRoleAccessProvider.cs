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

    public AccessProviderCapabilities Capabilities => _definition.ClaimTypes.Count == 0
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
            foreach (var claimType in _definition.ClaimTypes)
            {
                foreach (var value in claims.FindAll(claimType).Select(c => c.Value).Distinct(StringComparer.Ordinal).Where(known.Contains))
                    assignments.Add(new RoleAssignment($"claim:{claimType}:{value}", value, new Dictionary<string, ScopeConstraint>(), new Dictionary<PermissionId, IReadOnlyDictionary<string, ScopeConstraint>>()));
            }
        }

        var grants = _definition.Grants
            .Where(g => g.Principal == effective)
            .Select(g => new Grant(g.Permission, g.Constraints, new GrantProvenance("local-grant", null, null)))
            .ToList();

        return new AccessSource(_definition.Roles, assignments, grants, null);
    }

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
        // Claim assignments are unscoped and may name any defined role: validate each such shape.
        if (_definition.ClaimTypes.Count > 0)
        {
            foreach (var role in _definition.Roles)
                assignments.Add(new RoleAssignment($"claim:*:{role.RoleId}", role.RoleId, new Dictionary<string, ScopeConstraint>(), new Dictionary<PermissionId, IReadOnlyDictionary<string, ScopeConstraint>>()));
        }

        return new AccessSource(_definition.Roles, assignments, grants, null);
    }
}
