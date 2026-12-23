using Microsoft.Extensions.Configuration;
using NEvo.Core;
using NEvo.Authorization.Extensibility;

namespace NEvo.Authorization;

public sealed class LocalRolesBuilder
{
    private readonly Dictionary<string, LocalRoleBuilder> _roles = new(StringComparer.Ordinal);
    private readonly List<ClaimAssignmentSource> _claimSources = [];
    private readonly List<PrincipalAssignment> _assignments = [];
    private readonly List<PrincipalGrant> _grants = [];

    public LocalRoleBuilder Role(string roleId)
    {
        Check.NullOrEmpty(roleId);
        if (!_roles.TryGetValue(roleId, out var role))
            _roles[roleId] = role = new LocalRoleBuilder(roleId);
        return role;
    }

    /// <summary>
    /// Claim value = role id (unscoped). An unscoped assignment grants scoped permissions nothing (fail closed); use
    /// <see cref="AssignFromClaim(string, Action{AssignmentBuilder})"/> or <see cref="AssignFromScopedClaim"/> for those.
    /// Subject resolution is then unavailable.
    /// </summary>
    public LocalRolesBuilder AssignFromClaim(string claimType = "role")
        => AddClaimSource(new ClaimAssignmentSource(claimType, ClaimAssignmentMode.Unscoped, null));

    /// <summary>
    /// Claim value = role id; every role taken from this claim type gets the scope configured here, and the restrictions of the
    /// permissions it grants. A restriction on a permission that no defined role grants is a mistake and disables the whole claim
    /// source: nothing is assigned from this claim type. The scope is configuration, never derived from other claims. Subject
    /// resolution is then unavailable.
    /// </summary>
    public LocalRolesBuilder AssignFromClaim(string claimType, Action<AssignmentBuilder> configure)
    {
        Check.NullOrEmpty(claimType);
        Check.Null(configure);
        var builder = new AssignmentBuilder();
        configure(builder);
        return AddClaimSource(new ClaimAssignmentSource(claimType, ClaimAssignmentMode.ConfiguredScope, builder));
    }

    /// <summary>
    /// Each claim value carries one role and that role's own scope, so the relationship between a role and its scope is
    /// kept per value and independent claims are never crossed. Format: <c>roleId[;segment]*</c> where a segment is
    /// <c>dimension=v1,v2</c> (scope; <c>*</c> = explicitly unrestricted) or <c>permission.id:dimension=v1,v2</c>
    /// (restriction; must be a subset of the scope). A bare <c>roleId</c> is an unscoped assignment. A malformed value
    /// contributes nothing. Subject resolution is then unavailable.
    /// </summary>
    public LocalRolesBuilder AssignFromScopedClaim(string claimType = "role")
        => AddClaimSource(new ClaimAssignmentSource(claimType, ClaimAssignmentMode.ScopedValue, null));

    private LocalRolesBuilder AddClaimSource(ClaimAssignmentSource source)
    {
        Check.NullOrEmpty(source.ClaimType);
        var existing = _claimSources.FindIndex(s => s.ClaimType == source.ClaimType);
        if (existing < 0)
            _claimSources.Add(source);
        else if (_claimSources[existing].Mode != source.Mode || source.Mode == ClaimAssignmentMode.ConfiguredScope)
            throw new AuthorizationConfigurationException($"Claim type '{source.ClaimType}' is assigned from more than once with different scoping.");
        return this;
    }

    public LocalRolesBuilder Assign(Principal principal, string roleId, Action<AssignmentBuilder>? configure = null)
    {
        Check.Null(principal);
        Check.NullOrEmpty(roleId);
        var builder = new AssignmentBuilder();
        configure?.Invoke(builder);
        _assignments.Add(new PrincipalAssignment(principal, roleId, builder.ScopeConstraints, builder.RestrictionConstraints));
        return this;
    }

    public LocalRolesBuilder Grant(Principal principal, PermissionId permission, Action<ConstraintBuilder>? configure = null)
    {
        Check.Null(principal);
        var builder = new ConstraintBuilder();
        configure?.Invoke(builder);
        _grants.Add(new PrincipalGrant(principal, permission, builder.Constraints));
        return this;
    }

    /// <summary>
    /// Binds the same model from configuration. Expected shape (all sections optional):
    /// <c>ClaimType</c>; <c>Roles:{roleId}:Permissions[]</c>;
    /// <c>Assignments[]:{Principal, Role, Scope:{dim: [values] | "*"}, Restrictions:{permission:{dim: [values] | "*"}}}</c>;
    /// <c>Grants[]:{Principal, Permission, Constraints:{dim: [values] | "*"}}</c>.
    /// Malformed configuration throws <see cref="AuthorizationConfigurationException"/>.
    /// </summary>
    public LocalRolesBuilder BindConfiguration(IConfigurationSection section)
    {
        Check.Null(section);
        try
        {
            var claimType = section["ClaimType"];
            if (!string.IsNullOrEmpty(claimType))
                AssignFromClaim(claimType);

            var scopedClaimType = section["ScopedClaimType"];
            if (!string.IsNullOrEmpty(scopedClaimType))
                AssignFromScopedClaim(scopedClaimType);

            foreach (var role in section.GetSection("Roles").GetChildren())
            {
                var builder = Role(role.Key);
                foreach (var permission in role.GetSection("Permissions").GetChildren())
                    builder.AddPermission(PermissionId.Parse(permission.Value ?? string.Empty));
            }

            foreach (var item in section.GetSection("Assignments").GetChildren())
            {
                var principal = Principal.ParseKey(item["Principal"] ?? string.Empty);
                var roleId = item["Role"];
                if (string.IsNullOrEmpty(roleId))
                    throw new ArgumentException("Assignment has no Role.");

                var restrictions = new Dictionary<PermissionId, IReadOnlyDictionary<string, ScopeConstraint>>();
                foreach (var restriction in item.GetSection("Restrictions").GetChildren())
                    restrictions[PermissionId.Parse(restriction.Key)] = ReadConstraints(restriction);

                _assignments.Add(new PrincipalAssignment(principal, roleId, ReadConstraints(item.GetSection("Scope")), restrictions));
            }

            foreach (var item in section.GetSection("Grants").GetChildren())
            {
                _grants.Add(new PrincipalGrant(
                    Principal.ParseKey(item["Principal"] ?? string.Empty),
                    PermissionId.Parse(item["Permission"] ?? string.Empty),
                    ReadConstraints(item.GetSection("Constraints"))));
            }
        }
        catch (ArgumentException ex)
        {
            throw new AuthorizationConfigurationException($"Invalid local roles configuration at '{section.Path}': {ex.Message}");
        }

        return this;
    }

    /// <summary>
    /// A restriction on a permission that is not granted (a mistyped id, say) would otherwise be dropped silently and leave
    /// the intended permission with the whole scope (DEC-34). The configuration is static, so it is checked here, once all
    /// roles are known: the invalid parts contribute nothing and each mistake is one diagnostic.
    /// </summary>
    internal LocalRolesDefinition Build()
    {
        var roles = _roles.Values.Select(r => new RoleDefinition(r.RoleId, r.Permissions.ToList())).ToList();
        var diagnostics = new List<GrantDiagnostic>();

        var assignments = new List<PrincipalAssignment>();
        foreach (var assignment in _assignments)
        {
            // An unknown role is the normalizer's UnknownRole, not a mistake of the restriction.
            var ungranted = _roles.TryGetValue(assignment.RoleId, out var role)
                ? assignment.Restrictions.Keys.Where(p => !role.Permissions.Contains(p)).ToList()
                : [];
            diagnostics.AddRange(ungranted.Select(p => Ungranted(
                $"Assignment of role '{assignment.RoleId}' to '{assignment.Principal.ToKey()}' restricts permission '{p}', which the role does not grant; the assignment is ignored.")));
            if (ungranted.Count == 0)
                assignments.Add(assignment);
        }

        var granted = roles.SelectMany(r => r.Permissions).ToHashSet();
        var claimSources = new List<ClaimAssignmentSource>();
        foreach (var source in _claimSources)
        {
            var ungranted = source.Configured?.RestrictionConstraints.Keys.Where(p => !granted.Contains(p)).ToList() ?? [];
            diagnostics.AddRange(ungranted.Select(p => Ungranted(
                $"Assignment from claim '{source.ClaimType}' restricts permission '{p}', which no defined role grants; nothing is assigned from this claim.")));
            // The source stays in the list, so the provider's capabilities do not widen because of the mistake.
            claimSources.Add(ungranted.Count == 0 ? source : source with { Mode = ClaimAssignmentMode.Rejected, Configured = null });
        }

        return new(roles, claimSources, assignments, [.. _grants], diagnostics);
    }

    private static GrantDiagnostic Ungranted(string message)
        => new(GrantDiagnosticKind.RestrictionOnUngrantedPermission, message, null);

    private static Dictionary<string, ScopeConstraint> ReadConstraints(IConfigurationSection section)
    {
        var result = new Dictionary<string, ScopeConstraint>(StringComparer.Ordinal);
        foreach (var dimension in section.GetChildren())
        {
            result[dimension.Key] = dimension.Value == "*"
                ? new ScopeConstraint.Unrestricted()
                : new ScopeConstraint.Values(dimension.GetChildren().Select(c => c.Value ?? string.Empty).ToHashSet(StringComparer.Ordinal));
        }

        return result;
    }
}

public sealed class LocalRoleBuilder
{
    private readonly List<PermissionId> _permissions = [];

    internal LocalRoleBuilder(string roleId) => RoleId = roleId;

    internal string RoleId { get; }

    internal IReadOnlyList<PermissionId> Permissions => _permissions;

    public LocalRoleBuilder Grants<TPermission>() where TPermission : IPermissionDefinition
        => AddPermission(TPermission.Descriptor.Id);

    internal LocalRoleBuilder AddPermission(PermissionId permission)
    {
        if (!_permissions.Contains(permission))
            _permissions.Add(permission);
        return this;
    }
}

public sealed class ConstraintBuilder
{
    internal Dictionary<string, ScopeConstraint> Constraints { get; } = new(StringComparer.Ordinal);

    public ConstraintBuilder Scope<T>(ScopeDimension<T> dimension, params T[] values) where T : IParsable<T>
    {
        Constraints[dimension.Id] = new ScopeConstraint.Values(values.Select(dimension.ToWire).ToHashSet(StringComparer.Ordinal));
        return this;
    }

    public ConstraintBuilder ScopeUnrestricted(ScopeDimension dimension)
    {
        Constraints[dimension.Id] = new ScopeConstraint.Unrestricted();
        return this;
    }
}

public sealed class AssignmentBuilder
{
    private readonly Dictionary<string, ScopeConstraint> _scope = new(StringComparer.Ordinal);
    private readonly Dictionary<PermissionId, Dictionary<string, ScopeConstraint>> _restrictions = [];

    internal IReadOnlyDictionary<string, ScopeConstraint> ScopeConstraints => _scope;

    internal IReadOnlyDictionary<PermissionId, IReadOnlyDictionary<string, ScopeConstraint>> RestrictionConstraints
        => _restrictions.ToDictionary(r => r.Key, r => (IReadOnlyDictionary<string, ScopeConstraint>)r.Value);

    public AssignmentBuilder Scope<T>(ScopeDimension<T> dimension, params T[] values) where T : IParsable<T>
    {
        _scope[dimension.Id] = new ScopeConstraint.Values(values.Select(dimension.ToWire).ToHashSet(StringComparer.Ordinal));
        return this;
    }

    public AssignmentBuilder ScopeUnrestricted(ScopeDimension dimension)
    {
        _scope[dimension.Id] = new ScopeConstraint.Unrestricted();
        return this;
    }

    public AssignmentBuilder Restrict<TPermission, T>(ScopeDimension<T> dimension, params T[] values)
        where TPermission : IPermissionDefinition where T : IParsable<T>
    {
        var id = TPermission.Descriptor.Id;
        if (!_restrictions.TryGetValue(id, out var restriction))
            _restrictions[id] = restriction = new Dictionary<string, ScopeConstraint>(StringComparer.Ordinal);
        restriction[dimension.Id] = new ScopeConstraint.Values(values.Select(dimension.ToWire).ToHashSet(StringComparer.Ordinal));
        return this;
    }
}

internal sealed record PrincipalAssignment(
    Principal Principal,
    string RoleId,
    IReadOnlyDictionary<string, ScopeConstraint> Scope,
    IReadOnlyDictionary<PermissionId, IReadOnlyDictionary<string, ScopeConstraint>> Restrictions);

internal enum ClaimAssignmentMode { Unscoped, ConfiguredScope, ScopedValue, Rejected }

internal sealed record ClaimAssignmentSource(string ClaimType, ClaimAssignmentMode Mode, AssignmentBuilder? Configured);

internal sealed record PrincipalGrant(Principal Principal, PermissionId Permission, IReadOnlyDictionary<string, ScopeConstraint> Constraints);

internal sealed record LocalRolesDefinition(
    IReadOnlyList<RoleDefinition> Roles,
    IReadOnlyList<ClaimAssignmentSource> ClaimSources,
    IReadOnlyList<PrincipalAssignment> Assignments,
    IReadOnlyList<PrincipalGrant> Grants,
    IReadOnlyList<GrantDiagnostic> Diagnostics);
