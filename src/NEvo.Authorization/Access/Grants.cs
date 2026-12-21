namespace NEvo.Authorization;

public abstract record ScopeConstraint
{
    private ScopeConstraint()
    {
    }

    /// <summary>A set of allowed wire values. An empty set means no access.</summary>
    public sealed record Values(IReadOnlySet<string> Items) : ScopeConstraint
    {
        public bool Equals(Values? other)
            => other is not null && (ReferenceEquals(Items, other.Items) || (Items.Count == other.Items.Count && Items.All(other.Items.Contains)));

        public override int GetHashCode()
            => Items.Aggregate(0, (hash, item) => hash ^ StringComparer.Ordinal.GetHashCode(item));
    }

    /// <summary>Explicitly all values of the dimension. Never implied.</summary>
    public sealed record Unrestricted() : ScopeConstraint;

    public static ScopeConstraint Of(params string[] items) => new Values(new System.Collections.Generic.HashSet<string>(items, StringComparer.Ordinal));
}

public sealed record GrantProvenance(string Source, string? RoleId, string? AssignmentId);

public sealed record Grant(
    PermissionId Permission,
    IReadOnlyDictionary<string, ScopeConstraint> Constraints,
    GrantProvenance? Provenance = null);

public sealed record AccessSnapshot(
    ExecutionIdentity Identity,
    IReadOnlyList<Grant> Grants,
    DateTimeOffset ResolvedAt,
    string? Revision);

[Flags]
public enum AccessProviderCapabilities
{
    None = 0,
    Grants = 1,
    SubjectResolution = 2
}

public sealed record AccessRequest(ExecutionIdentity Identity);

public interface IAccessProvider
{
    AccessProviderCapabilities Capabilities { get; }

    /// <summary>Returns raw access input; the framework normalizes it. Must not return Right on outage.</summary>
    Task<Either<Exception, AccessSource>> ResolveAsync(AccessRequest request, CancellationToken cancellationToken);
}

/// <summary>Raw, pre-normalization input (roles, assignments, direct grants).</summary>
public sealed record AccessSource(
    IReadOnlyList<RoleDefinition> Roles,
    IReadOnlyList<RoleAssignment> Assignments,
    IReadOnlyList<Grant> DirectGrants,
    string? Revision);

public sealed record RoleDefinition(string RoleId, IReadOnlyCollection<PermissionId> Permissions);

public sealed record RoleAssignment(
    string AssignmentId,
    string RoleId,
    IReadOnlyDictionary<string, ScopeConstraint> Scope,
    IReadOnlyDictionary<PermissionId, IReadOnlyDictionary<string, ScopeConstraint>> Restrictions);
