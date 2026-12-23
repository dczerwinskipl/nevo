using NEvo.Core;

using NEvo.Authorization;

namespace NEvo.Authorization.Extensibility;

public sealed record NormalizationResult(IReadOnlyList<Grant> Grants, IReadOnlyList<GrantDiagnostic> Diagnostics);

public sealed record GrantDiagnostic(GrantDiagnosticKind Kind, string Message, GrantProvenance? Provenance);

public enum GrantDiagnosticKind
{
    UnknownPermission,
    UndeclaredDimension,
    MissingDeclaredDimension,
    RestrictionNotSubset,
    UnparseableValue,
    UnknownRole,

    /// <summary>Local roles only: the configuration restricts a permission that is not granted. The normalizer does not report it.</summary>
    RestrictionOnUngrantedPermission
}

/// <summary>
/// Pure normalization of roles, assignments and direct grants into effective grants (DEC-03/04/05).
/// Intersection happens before union; grants are never merged, so correlated dimensions are preserved.
/// Invalid elements contribute nothing and produce a diagnostic.
/// </summary>
public static class GrantNormalizer
{
    private const string AssignmentSource = "role-assignment";
    private const string DirectSource = "direct-grant";

    public static NormalizationResult Normalize(AccessSource source, IPermissionRegistry registry)
    {
        Check.Null(source);
        Check.Null(registry);

        var grants = new List<Grant>();
        var diagnostics = new List<GrantDiagnostic>();

        var rolePermissions = new Dictionary<string, List<PermissionId>>(StringComparer.Ordinal);
        foreach (var role in source.Roles)
        {
            if (!rolePermissions.TryGetValue(role.RoleId, out var list))
                rolePermissions[role.RoleId] = list = [];
            list.AddRange(role.Permissions.Where(p => !list.Contains(p)));
        }

        foreach (var assignment in source.Assignments)
        {
            var provenance = new GrantProvenance(AssignmentSource, assignment.RoleId, assignment.AssignmentId);

            if (!rolePermissions.TryGetValue(assignment.RoleId, out var permissions))
            {
                diagnostics.Add(new(GrantDiagnosticKind.UnknownRole, $"Assignment '{assignment.AssignmentId}' references unknown role '{assignment.RoleId}'.", provenance));
                continue;
            }

            if (!RestrictionsAreSubsets(assignment, provenance, diagnostics))
                continue;

            foreach (var permission in permissions)
            {
                var constraints = assignment.Restrictions.TryGetValue(permission, out var restriction)
                    ? Intersect(assignment.Scope, restriction)
                    : assignment.Scope;

                AddIfApplicable(permission, constraints, provenance, registry, grants, diagnostics);
            }
        }

        foreach (var direct in source.DirectGrants)
            AddIfApplicable(direct.Permission, direct.Constraints, direct.Provenance ?? new GrantProvenance(DirectSource, null, null), registry, grants, diagnostics);

        return new NormalizationResult(grants, diagnostics);
    }

    private static bool RestrictionsAreSubsets(RoleAssignment assignment, GrantProvenance provenance, List<GrantDiagnostic> diagnostics)
    {
        foreach (var (permission, restriction) in assignment.Restrictions)
        {
            foreach (var (dimension, restricted) in restriction)
            {
                assignment.Scope.TryGetValue(dimension, out var scope);
                if (IsSubset(restricted, scope))
                    continue;

                diagnostics.Add(new(
                    GrantDiagnosticKind.RestrictionNotSubset,
                    $"Assignment '{assignment.AssignmentId}': restriction of '{permission}' on dimension '{dimension}' is not a subset of the assignment scope; the whole assignment is ignored.",
                    provenance));
                return false;
            }
        }

        return true;
    }

    // An absent scope dimension is treated as the empty set.
    private static bool IsSubset(ScopeConstraint restricted, ScopeConstraint? scope) => (restricted, scope) switch
    {
        (ScopeConstraint.Values { Items.Count: 0 }, _) => true,
        (_, ScopeConstraint.Unrestricted) => true,
        (ScopeConstraint.Values r, ScopeConstraint.Values s) => r.Items.All(s.Items.Contains),
        _ => false
    };

    private static IReadOnlyDictionary<string, ScopeConstraint> Intersect(
        IReadOnlyDictionary<string, ScopeConstraint> scope,
        IReadOnlyDictionary<string, ScopeConstraint> restriction)
    {
        var result = new Dictionary<string, ScopeConstraint>(scope, StringComparer.Ordinal);
        foreach (var (dimension, restricted) in restriction)
        {
            result[dimension] = !scope.TryGetValue(dimension, out var current)
                ? restricted
                : (current, restricted) switch
                {
                    (ScopeConstraint.Unrestricted, _) => restricted,
                    (_, ScopeConstraint.Unrestricted) => current,
                    (ScopeConstraint.Values a, ScopeConstraint.Values b) => new ScopeConstraint.Values(a.Items.Where(b.Items.Contains).ToHashSet(StringComparer.Ordinal)),
                    _ => new ScopeConstraint.Values(new System.Collections.Generic.HashSet<string>(StringComparer.Ordinal)) // Unknown pair: fail closed.
                };
        }

        return result;
    }

    private static void AddIfApplicable(
        PermissionId permission,
        IReadOnlyDictionary<string, ScopeConstraint> constraints,
        GrantProvenance provenance,
        IPermissionRegistry registry,
        List<Grant> grants,
        List<GrantDiagnostic> diagnostics)
    {
        var descriptor = registry.Find(permission).IfNoneUnsafe((PermissionDescriptor?)null);
        if (descriptor is null)
        {
            diagnostics.Add(new(GrantDiagnosticKind.UnknownPermission, $"Permission '{permission}' is not registered.", provenance));
            return;
        }

        var declared = descriptor.Dimensions.ToDictionary(d => d.Id, StringComparer.Ordinal);

        foreach (var dimension in constraints.Keys)
        {
            if (!declared.ContainsKey(dimension))
            {
                diagnostics.Add(new(GrantDiagnosticKind.UndeclaredDimension, $"Permission '{permission}' does not declare dimension '{dimension}'; the grant is inapplicable.", provenance));
                return;
            }
        }

        foreach (var dimension in declared.Keys)
        {
            if (!constraints.ContainsKey(dimension))
            {
                diagnostics.Add(new(GrantDiagnosticKind.MissingDeclaredDimension, $"Permission '{permission}' declares dimension '{dimension}' but the grant has no constraint for it; no access through this grant.", provenance));
                return;
            }
        }

        foreach (var (dimension, constraint) in constraints)
        {
            if (constraint is ScopeConstraint.Unrestricted)
                continue;
            if (constraint is not ScopeConstraint.Values values)
                return; // An unknown kind fails closed: the grant is dropped.

            var hasInvalid = values.Items.Any(v => !declared[dimension].IsValidWireValue(v));
            if (hasInvalid)
            {
                var invalid = values.Items.First(v => !declared[dimension].IsValidWireValue(v));
                diagnostics.Add(new(GrantDiagnosticKind.UnparseableValue, $"Value '{invalid ?? "<null>"}' is not a valid '{declared[dimension].ValueType.Name}' for dimension '{dimension}' of '{permission}'; the grant is ignored.", provenance));
                return;
            }
        }

        // An empty value set means no access: nothing to contribute.
        if (constraints.Values.Any(c => c is ScopeConstraint.Values { Items.Count: 0 }))
            return;

        grants.Add(new Grant(permission, new Dictionary<string, ScopeConstraint>(constraints, StringComparer.Ordinal), provenance));
    }
}
