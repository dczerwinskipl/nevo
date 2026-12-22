using Microsoft.Extensions.Configuration;
using NEvo.Core;
using NEvo.Authorization.Extensibility;

namespace NEvo.Authorization;

public sealed class LocalRolesBuilder
{
    private readonly Dictionary<string, LocalRoleBuilder> _roles = new(StringComparer.Ordinal);
    private readonly List<string> _claimTypes = [];
    private readonly List<PrincipalAssignment> _assignments = [];
    private readonly List<PrincipalGrant> _grants = [];

    public LocalRoleBuilder Role(string roleId)
    {
        Check.NullOrEmpty(roleId);
        if (!_roles.TryGetValue(roleId, out var role))
            _roles[roleId] = role = new LocalRoleBuilder(roleId);
        return role;
    }

    /// <summary>Claim value = role id (unscoped). Subject resolution is then unavailable.</summary>
    public LocalRolesBuilder AssignFromClaim(string claimType = "role")
    {
        Check.NullOrEmpty(claimType);
        if (!_claimTypes.Contains(claimType))
            _claimTypes.Add(claimType);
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

    internal LocalRolesDefinition Build() => new(
        _roles.Values.Select(r => new RoleDefinition(r.RoleId, r.Permissions.ToList())).ToList(),
        [.. _claimTypes],
        [.. _assignments],
        [.. _grants]);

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

internal sealed record PrincipalGrant(Principal Principal, PermissionId Permission, IReadOnlyDictionary<string, ScopeConstraint> Constraints);

internal sealed record LocalRolesDefinition(
    IReadOnlyList<RoleDefinition> Roles,
    IReadOnlyList<string> ClaimTypes,
    IReadOnlyList<PrincipalAssignment> Assignments,
    IReadOnlyList<PrincipalGrant> Grants);
