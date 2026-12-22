namespace NEvo.Iam.Management;

internal enum CatalogStatus
{
    Active,
    Missing
}

internal enum ProposalStatus
{
    Pending,
    Applied,
    Dismissed
}

/// <summary>A catalog entry, keyed by (<see cref="Source"/>, <see cref="PermissionId"/>); <see cref="DescriptorHash"/> is its version.</summary>
internal sealed class CatalogPermission
{
    public string Source { get; set; } = default!;

    public string PermissionId { get; set; } = default!;

    public string DisplayName { get; set; } = default!;

    public string? Group { get; set; }

    /// <summary>JSON array of <c>{id, type}</c>.</summary>
    public string Dimensions { get; set; } = "[]";

    public string DescriptorHash { get; set; } = default!;

    public CatalogStatus Status { get; set; }

    public DateTimeOffset FirstSeenAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}

internal sealed class RoleEntity
{
    public string RoleId { get; set; } = default!;

    public string DisplayName { get; set; } = default!;

    /// <summary>The template this role was created from; null for an administrator-created role.</summary>
    public string? TemplateId { get; set; }

    /// <summary>The template hash the role was created from or last aligned with.</summary>
    public string? TemplateHash { get; set; }

    /// <summary>A system role: it cannot be deleted.</summary>
    public bool IsSystem { get; set; }

    /// <summary>
    /// The concurrency token of the role's permissions and assignments, incremented by the application (architecture §7d):
    /// see <see cref="Features.RoleRevision"/>. Not exposed by any query, command or audit record.
    /// </summary>
    public long Revision { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}

internal sealed class RolePermission
{
    public string RoleId { get; set; } = default!;

    public string PermissionId { get; set; } = default!;
}

/// <summary>A changed template definition waiting for an administrator (G2). Unique per (template, hash).</summary>
internal sealed class RoleTemplateProposal
{
    public Guid Id { get; set; }

    public string TemplateId { get; set; } = default!;

    public string RoleId { get; set; } = default!;

    public string TemplateHash { get; set; } = default!;

    public string DisplayName { get; set; } = default!;

    /// <summary>JSON array of the proposed permission ids.</summary>
    public string Permissions { get; set; } = "[]";

    public ProposalStatus Status { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? ResolvedAt { get; set; }
}

/// <summary>Subject → role. (SubjectKind, SubjectId) is a non-unique lookup index (DEC-15).</summary>
internal sealed class RoleAssignmentEntity
{
    public Guid AssignmentId { get; set; }

    public string SubjectKind { get; set; } = default!;

    public string SubjectId { get; set; } = default!;

    public string RoleId { get; set; } = default!;

    /// <summary>JSON <see cref="ScopeJson"/>: dimension → constraint.</summary>
    public string Scope { get; set; } = "{}";

    /// <summary>JSON: permission id → dimension → constraint.</summary>
    public string Restrictions { get; set; } = "{}";

    public string? Provenance { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>Subject → permission. (SubjectKind, SubjectId) is a non-unique lookup index (DEC-15).</summary>
internal sealed class DirectGrantEntity
{
    public Guid GrantId { get; set; }

    public string SubjectKind { get; set; } = default!;

    public string SubjectId { get; set; } = default!;

    public string PermissionId { get; set; } = default!;

    public string Constraints { get; set; } = "{}";

    public string? Provenance { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>A completed bootstrap run: the nonce is its business identity; the subject pair is a non-unique lookup index.</summary>
internal sealed class BootstrapRunEntity
{
    public string Nonce { get; set; } = default!;

    public string SubjectKind { get; set; } = default!;

    public string SubjectId { get; set; } = default!;

    public DateTimeOffset CompletedAt { get; set; }

    public Guid? AuditEntryId { get; set; }
}
