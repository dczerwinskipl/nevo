using NEvo.Authorization.Extensibility;

namespace NEvo.Authorization;

public sealed record Grant(
    PermissionId Permission,
    IReadOnlyDictionary<string, ScopeConstraint> Constraints,
    GrantProvenance? Provenance = null);
