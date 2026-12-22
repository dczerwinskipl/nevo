using NEvo.Authorization;
using NEvo.Messaging.Cqrs.Commands;
using NEvo.Messaging.Cqrs.Queries;

namespace NEvo.Iam;

// IAM management messages (architecture §7). Each one carries [RequirePermission<…>]; its handler checks the same permission
// again with the local provider, in-process. Commands are audited operations on store "nevo-iam" and apply anti-escalation.
// Wire types use string ids only.

/// <summary>Creates a role (<c>iam.roles.manage</c>). The actor must hold every permission it names.</summary>
[RequirePermission<ManageRoles>]
public sealed record CreateRole(string RoleId, string DisplayName, IReadOnlyList<string> Permissions) : Command;

/// <summary>
/// Replaces the permissions of a non-system role (<c>iam.roles.manage</c>). Every grant it adds to an existing assignee must be
/// covered by the actor's own grants, and then the actor also needs <c>iam.access.manage</c>.
/// </summary>
[RequirePermission<ManageRoles>]
public sealed record UpdateRolePermissions(string RoleId, IReadOnlyList<string> Permissions) : Command;

/// <summary>Applies a pending role template proposal to its role (<c>iam.roles.manage</c>), with the rule of <see cref="UpdateRolePermissions"/>.</summary>
[RequirePermission<ManageRoles>]
public sealed record ApplyRoleTemplateProposal(string ProposalId) : Command;

/// <summary>Dismisses a pending role template proposal (<c>iam.roles.manage</c>); the role is unchanged.</summary>
[RequirePermission<ManageRoles>]
public sealed record DismissRoleTemplateProposal(string ProposalId) : Command;

/// <summary>
/// Assigns a role to a subject within a scope, optionally narrowed per permission (<c>iam.access.manage</c>). Every resulting
/// effective grant must be covered by one of the actor's own effective grants.
/// </summary>
[RequirePermission<ManageAccess>]
public sealed record AssignRole(SubjectRef Subject, string RoleId, ScopeDto Scope, IReadOnlyDictionary<string, ScopeDto>? Restrictions) : Command;

/// <summary>Revokes a role assignment (<c>iam.access.manage</c>).</summary>
[RequirePermission<ManageAccess>]
public sealed record RevokeAssignment(string AssignmentId) : Command;

/// <summary>Grants one permission directly to a subject (<c>iam.access.manage</c>); the grant must be covered by the actor's own grants.</summary>
[RequirePermission<ManageAccess>]
public sealed record GrantPermission(SubjectRef Subject, string Permission, ScopeDto Scope) : Command;

/// <summary>Revokes a direct grant (<c>iam.access.manage</c>).</summary>
[RequirePermission<ManageAccess>]
public sealed record RevokeGrant(string GrantId) : Command;

/// <summary>The permission catalog (<c>iam.catalog.read</c>).</summary>
[RequirePermission<ReadCatalog>]
public sealed record GetCatalog() : Query<CatalogDto>;

/// <summary>The roles with their permissions and pending template proposals (<c>iam.roles.read</c>).</summary>
[RequirePermission<ReadRoles>]
public sealed record GetRoles() : Query<IReadOnlyList<RoleDto>>;

/// <summary>A subject's assignments, direct grants and effective grants with provenance (<c>iam.access.read</c>).</summary>
[RequirePermission<ReadAccess>]
public sealed record GetSubjectAccess(SubjectRef Subject) : Query<SubjectAccessDto>;

/// <summary>
/// The IAM audit log (<c>iam.audit.read</c>): records with <c>RecordedAt &gt;= From</c>, oldest first, at most
/// <paramref name="Take"/> (1–1000).
/// </summary>
[RequirePermission<ReadAudit>]
public sealed record GetAuditLog(DateTimeOffset? From, int Take) : Query<IReadOnlyList<AuditEntryDto>>;

/// <summary>Scope constraints by dimension id.</summary>
public sealed record ScopeDto(IReadOnlyDictionary<string, ScopeValueDto> Dimensions)
{
    /// <summary>No dimensions: the scope of an unscoped permission.</summary>
    public static ScopeDto None { get; } = new(new Dictionary<string, ScopeValueDto>());
}

/// <summary>Either a non-empty set of wire values or <see cref="Unrestricted"/> (explicitly all values), never both.</summary>
public sealed record ScopeValueDto(IReadOnlyList<string>? Values, bool Unrestricted)
{
    public static ScopeValueDto Of(params string[] values) => new(values, false);

    public static ScopeValueDto All { get; } = new(null, true);
}

public sealed record CatalogDto(IReadOnlyList<CatalogPermissionDto> Permissions);

/// <summary>A catalog entry; <see cref="Version"/> is the descriptor hash, <see cref="Status"/> is <c>Active</c> or <c>Missing</c>.</summary>
public sealed record CatalogPermissionDto(
    string Source, string Permission, string DisplayName, string? Group, IReadOnlyList<string> Dimensions, string Version, string Status);

public sealed record RoleDto(
    string RoleId,
    string DisplayName,
    IReadOnlyList<string> Permissions,
    string? TemplateId,
    bool IsSystem,
    IReadOnlyList<RoleTemplateProposalDto> PendingProposals);

public sealed record RoleTemplateProposalDto(string ProposalId, string TemplateId, string DisplayName, IReadOnlyList<string> Permissions, DateTimeOffset CreatedAt);

public sealed record SubjectAccessDto(
    SubjectRef Subject,
    IReadOnlyList<AssignmentDto> Assignments,
    IReadOnlyList<DirectGrantDto> Grants,
    IReadOnlyList<EffectiveGrantDto> EffectiveGrants);

public sealed record AssignmentDto(
    string AssignmentId, string RoleId, ScopeDto Scope, IReadOnlyDictionary<string, ScopeDto> Restrictions, string? Provenance, DateTimeOffset CreatedAt);

/// <summary>A stored direct grant; <see cref="Provenance"/> is, for example, <c>bootstrap:&lt;nonce&gt;</c> or <c>management</c>.</summary>
public sealed record DirectGrantDto(string GrantId, string Permission, ScopeDto Scope, string? Provenance, DateTimeOffset CreatedAt);

/// <summary>
/// An effective grant after normalization. <see cref="Source"/> is <c>role-assignment</c> (with <see cref="RoleId"/>) or
/// <c>direct-grant</c>; <see cref="SourceId"/> is the assignment or grant id.
/// </summary>
public sealed record EffectiveGrantDto(string Permission, ScopeDto Scope, string Source, string? RoleId, string? SourceId);

/// <summary>One append-only audit record; <see cref="Details"/> are already redacted.</summary>
public sealed record AuditEntryDto(
    string Id,
    string OperationId,
    string? ParentOperationId,
    string Operation,
    string Action,
    string Outcome,
    string Source,
    SubjectRef? Actor,
    string? Target,
    string? ReasonCode,
    IReadOnlyDictionary<string, string>? Details,
    string? CorrelationId,
    DateTimeOffset RecordedAt);
