using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using NEvo.Audit;
using NEvo.Authorization;
using NEvo.Authorization.Extensibility;
using NEvo.Core;

namespace NEvo.Iam.Management;

/// <summary>
/// The IAM management commands (architecture §7): validation against the catalog (DEC-03, DEC-04), anti-escalation (DEC-17) and
/// one success record per change through <see cref="IAuditLog"/>. Scoped: it writes through the enlisted <see cref="IamDbContext"/>
/// of the command's audited operation. Every check runs before the first write, so a denial or a validation failure changes
/// nothing and is classified by the NEvo.Audit observer from the command's <c>Left</c>: no failure record is written here.
/// </summary>
internal sealed class IamManagementService(
    IamDbContext db,
    IAuditLog audit,
    IAuthorizer authorizer,
    IPermissionRegistry registry,
    TimeProvider clock)
{
    internal const string ManagementProvenance = "management";

    private readonly IamDbContext _db = Check.Null(db);
    private readonly IAuditLog _audit = Check.Null(audit);
    private readonly IAuthorizer _authorizer = Check.Null(authorizer);
    private readonly IPermissionRegistry _registry = Check.Null(registry);
    private readonly TimeProvider _clock = Check.Null(clock);

    // ---- roles -----------------------------------------------------------------------------------------------------------

    public async Task<Either<Exception, Unit>> CreateRoleAsync(CreateRole command, CancellationToken cancellationToken)
    {
        if (await RequireAsync(ManageRoles.Descriptor, cancellationToken) is { } denied)
            return denied;

        Check.Null(command);
        if (Validation.RoleId(command.RoleId) is { } invalidId)
            return invalidId;
        if (Validation.DisplayName(command.DisplayName) is { } invalidName)
            return invalidName;
        if (await _db.Set<RoleEntity>().AnyAsync(r => r.RoleId == command.RoleId, cancellationToken))
            return Validation.Invalid($"Role '{command.RoleId}' already exists.");

        if ((await ResolvePermissionsAsync(command.Permissions, cancellationToken)).Failed(out var permissionsError, out var descriptors))
            return permissionsError;

        // Defining a role is a management operation too: the actor can only name what they hold (DEC-17).
        if (await EnsureHeldAsync(descriptors, cancellationToken) is { } escalation)
            return escalation;

        var now = _clock.GetUtcNow();
        _db.Add(new RoleEntity { RoleId = command.RoleId, DisplayName = command.DisplayName, IsSystem = false, CreatedAt = now, UpdatedAt = now });
        foreach (var descriptor in descriptors)
            _db.Add(new RolePermission { RoleId = command.RoleId, PermissionId = descriptor.Id.Value });

        _audit.Record(new AuditEvent(IamAuditActions.RoleCreated, command.RoleId, Details(("displayName", command.DisplayName), ("permissions", Ids(descriptors)))));
        await _db.SaveChangesAsync(cancellationToken);
        return Unit.Default;
    }

    public async Task<Either<Exception, Unit>> UpdateRolePermissionsAsync(UpdateRolePermissions command, CancellationToken cancellationToken)
    {
        if (await RequireAsync(ManageRoles.Descriptor, cancellationToken) is { } denied)
            return denied;

        Check.Null(command);
        var role = await _db.Set<RoleEntity>().FirstOrDefaultAsync(r => r.RoleId == command.RoleId, cancellationToken);
        if (role is null)
            return Validation.Invalid($"Role '{command.RoleId}' does not exist.");
        if (role.IsSystem)
            return Validation.Invalid($"Role '{role.RoleId}' is a system role: its permissions change only through its template proposals.");

        if ((await ResolvePermissionsAsync(command.Permissions, cancellationToken)).Failed(out var permissionsError, out var permissions))
            return permissionsError;

        if ((await ChangeRolePermissionsAsync(role, permissions, cancellationToken)).Failed(out var changeError, out var change))
            return changeError;

        var (added, removed) = change;
        _audit.Record(new AuditEvent(IamAuditActions.RolePermissionsUpdated, role.RoleId, Details(("added", Ids(added)), ("removed", Ids(removed)))));
        await _db.SaveChangesAsync(cancellationToken);
        return Unit.Default;
    }

    public async Task<Either<Exception, Unit>> ApplyProposalAsync(ApplyRoleTemplateProposal command, CancellationToken cancellationToken)
    {
        if (await RequireAsync(ManageRoles.Descriptor, cancellationToken) is { } denied)
            return denied;

        Check.Null(command);
        if ((await PendingProposalAsync(command.ProposalId, cancellationToken)).Failed(out var proposalError, out var pending))
            return proposalError;

        var role = await _db.Set<RoleEntity>().FirstOrDefaultAsync(r => r.RoleId == pending.RoleId, cancellationToken);
        if (role is null || role.TemplateId != pending.TemplateId)
            return Validation.Invalid($"The role of proposal '{command.ProposalId}' no longer exists or is no longer created from template '{pending.TemplateId}'.");

        var proposed = JsonSerializer.Deserialize<string[]>(pending.Permissions) ?? [];
        if ((await ResolvePermissionsAsync(proposed, cancellationToken)).Failed(out var permissionsError, out var permissions))
            return permissionsError;

        if ((await ChangeRolePermissionsAsync(role, permissions, cancellationToken)).Failed(out var changeError, out var change))
            return changeError;

        var now = _clock.GetUtcNow();
        var previous = role.TemplateHash ?? string.Empty;
        role.DisplayName = pending.DisplayName;
        role.TemplateHash = pending.TemplateHash;
        pending.Status = ProposalStatus.Applied;
        pending.ResolvedAt = now;

        var (added, removed) = change;
        _audit.Record(new AuditEvent(
            IamAuditActions.ProposalApplied, role.RoleId,
            Details(("proposal", pending.Id.ToString("D")), ("template", pending.TemplateId), ("version", pending.TemplateHash),
                ("previousVersion", previous), ("added", Ids(added)), ("removed", Ids(removed)))));
        await _db.SaveChangesAsync(cancellationToken);
        return Unit.Default;
    }

    public async Task<Either<Exception, Unit>> DismissProposalAsync(DismissRoleTemplateProposal command, CancellationToken cancellationToken)
    {
        if (await RequireAsync(ManageRoles.Descriptor, cancellationToken) is { } denied)
            return denied;

        Check.Null(command);
        if ((await PendingProposalAsync(command.ProposalId, cancellationToken)).Failed(out var proposalError, out var pending))
            return proposalError;

        pending.Status = ProposalStatus.Dismissed;
        pending.ResolvedAt = _clock.GetUtcNow();
        _audit.Record(new AuditEvent(
            IamAuditActions.ProposalDismissed, pending.RoleId,
            Details(("proposal", pending.Id.ToString("D")), ("template", pending.TemplateId), ("version", pending.TemplateHash))));
        await _db.SaveChangesAsync(cancellationToken);
        return Unit.Default;
    }

    // ---- access ----------------------------------------------------------------------------------------------------------

    public async Task<Either<Exception, Unit>> AssignRoleAsync(AssignRole command, CancellationToken cancellationToken)
    {
        if (await RequireAsync(ManageAccess.Descriptor, cancellationToken) is { } denied)
            return denied;

        Check.Null(command);
        if (Validation.Subject(command.Subject) is { } invalidSubject)
            return invalidSubject;

        var role = await _db.Set<RoleEntity>().AsNoTracking().FirstOrDefaultAsync(r => r.RoleId == command.RoleId, cancellationToken);
        if (role is null)
            return Validation.Invalid($"Role '{command.RoleId}' does not exist.");

        var rolePermissions = await RolePermissionsAsync(role.RoleId, cancellationToken);
        if (Validation.Scope(command.Scope, "scope").Failed(out var scopeError, out var constraints))
            return scopeError;

        // DEC-04: every scope dimension must be declared by a permission of the role.
        var declared = rolePermissions.SelectMany(p => p.Dimensions.Select(d => d.Id)).ToHashSet(StringComparer.Ordinal);
        var undeclared = constraints.Keys.Where(d => !declared.Contains(d)).Order(StringComparer.Ordinal).ToArray();
        if (undeclared.Length > 0)
            return Validation.Invalid($"No permission of role '{role.RoleId}' declares the scope dimension(s) {string.Join(", ", undeclared)}.");

        var restrictions = new Dictionary<PermissionId, IReadOnlyDictionary<string, ScopeConstraint>>();
        foreach (var (raw, restrictionDto) in command.Restrictions ?? new Dictionary<string, ScopeDto>())
        {
            var permission = rolePermissions.FirstOrDefault(p => p.Id.Value == raw);
            if (permission is null)
                return Validation.Invalid($"The restriction names '{raw}', which is not a permission of role '{role.RoleId}'.");

            if (Validation.Scope(restrictionDto, $"restriction of '{raw}'").Failed(out var restrictionError, out var restricted))
                return restrictionError;

            // DEC-04: a restriction constrains only dimensions its permission declares; DEC-03: it only narrows the scope.
            foreach (var (dimension, constraint) in restricted)
            {
                if (permission.Dimensions.All(d => d.Id != dimension))
                    return Validation.Invalid($"Permission '{raw}' does not declare dimension '{dimension}'.");
                if (!constraints.TryGetValue(dimension, out var scoped) || !AntiEscalation.Covers(scoped, constraint))
                    return Validation.Invalid($"The restriction of '{raw}' on dimension '{dimension}' is not a subset of the assignment scope.");
            }

            restrictions[permission.Id] = restricted;
        }

        var assignmentId = Guid.NewGuid();
        var candidate = new RoleAssignment(assignmentId.ToString("D"), role.RoleId, constraints, restrictions);
        var normalized = GrantNormalizer.Normalize(
            new AccessSource([new RoleDefinition(role.RoleId, [.. rolePermissions.Select(p => p.Id)])], [candidate], [], null), _registry);
        if (Validation.Rejected(normalized, GrantDiagnosticKind.UnparseableValue, GrantDiagnosticKind.RestrictionNotSubset, GrantDiagnosticKind.UnknownPermission) is { } rejected)
            return rejected;

        if (await EnsureCoveredAsync(normalized.Grants, cancellationToken) is { } escalation)
            return escalation;

        var subject = command.Subject;
        _db.Add(new RoleAssignmentEntity
        {
            AssignmentId = assignmentId,
            SubjectKind = subject.Kind,
            SubjectId = subject.Id,
            RoleId = role.RoleId,
            Scope = ScopeJson.Serialize(constraints),
            Restrictions = ScopeJson.SerializeRestrictions(restrictions),
            Provenance = ManagementProvenance,
            CreatedAt = _clock.GetUtcNow()
        });
        _audit.Record(new AuditEvent(
            IamAuditActions.RoleAssigned, subject.ToString(),
            Details(("role", role.RoleId), ("assignment", assignmentId.ToString("D")), ("scope", ScopeJson.Serialize(constraints)),
                ("restrictions", ScopeJson.SerializeRestrictions(restrictions)))));
        await _db.SaveChangesAsync(cancellationToken);
        return Unit.Default;
    }

    public async Task<Either<Exception, Unit>> RevokeAssignmentAsync(RevokeAssignment command, CancellationToken cancellationToken)
    {
        if (await RequireAsync(ManageAccess.Descriptor, cancellationToken) is { } denied)
            return denied;

        Check.Null(command);
        if (!Guid.TryParse(command.AssignmentId, out var id))
            return Validation.Invalid($"'{command.AssignmentId}' is not an assignment id.");
        var assignment = await _db.Set<RoleAssignmentEntity>().FirstOrDefaultAsync(a => a.AssignmentId == id, cancellationToken);
        if (assignment is null)
            return Validation.Invalid($"Assignment '{command.AssignmentId}' does not exist.");

        _db.Remove(assignment);
        _audit.Record(new AuditEvent(
            IamAuditActions.AssignmentRevoked, $"{assignment.SubjectKind}:{assignment.SubjectId}",
            Details(("role", assignment.RoleId), ("assignment", id.ToString("D")))));
        await _db.SaveChangesAsync(cancellationToken);
        return Unit.Default;
    }

    public async Task<Either<Exception, Unit>> GrantPermissionAsync(GrantPermission command, CancellationToken cancellationToken)
    {
        if (await RequireAsync(ManageAccess.Descriptor, cancellationToken) is { } denied)
            return denied;

        Check.Null(command);
        if (Validation.Subject(command.Subject) is { } invalidSubject)
            return invalidSubject;

        if ((await ResolvePermissionsAsync([command.Permission], cancellationToken)).Failed(out var resolvedError, out var resolved))
            return resolvedError;
        var descriptor = resolved[0];

        if (Validation.Scope(command.Scope, "scope").Failed(out var scopeError, out var constraints))
            return scopeError;

        // DEC-04: exactly the declared dimensions; an undeclared one is rejected, a missing one would grant nothing.
        var declared = descriptor.Dimensions.Select(d => d.Id).ToHashSet(StringComparer.Ordinal);
        if (constraints.Keys.FirstOrDefault(d => !declared.Contains(d)) is { } undeclared)
            return Validation.Invalid($"Permission '{descriptor.Id}' does not declare dimension '{undeclared}'.");
        if (declared.FirstOrDefault(d => !constraints.ContainsKey(d)) is { } missing)
            return Validation.Invalid($"Permission '{descriptor.Id}' declares dimension '{missing}'; the grant must constrain it (values or unrestricted).");

        var grantId = Guid.NewGuid();
        var normalized = GrantNormalizer.Normalize(
            new AccessSource([], [], [new Grant(descriptor.Id, constraints, new GrantProvenance("direct-grant", null, grantId.ToString("D")))], null), _registry);
        if (Validation.Rejected(normalized, Enum.GetValues<GrantDiagnosticKind>()) is { } rejected)
            return rejected;

        if (await EnsureCoveredAsync(normalized.Grants, cancellationToken) is { } escalation)
            return escalation;

        var subject = command.Subject;
        _db.Add(new DirectGrantEntity
        {
            GrantId = grantId,
            SubjectKind = subject.Kind,
            SubjectId = subject.Id,
            PermissionId = descriptor.Id.Value,
            Constraints = ScopeJson.Serialize(constraints),
            Provenance = ManagementProvenance,
            CreatedAt = _clock.GetUtcNow()
        });
        _audit.Record(new AuditEvent(
            IamAuditActions.PermissionGranted, subject.ToString(),
            Details(("permission", descriptor.Id.Value), ("grant", grantId.ToString("D")), ("scope", ScopeJson.Serialize(constraints)))));
        await _db.SaveChangesAsync(cancellationToken);
        return Unit.Default;
    }

    public async Task<Either<Exception, Unit>> RevokeGrantAsync(RevokeGrant command, CancellationToken cancellationToken)
    {
        if (await RequireAsync(ManageAccess.Descriptor, cancellationToken) is { } denied)
            return denied;

        Check.Null(command);
        if (!Guid.TryParse(command.GrantId, out var id))
            return Validation.Invalid($"'{command.GrantId}' is not a grant id.");
        var grant = await _db.Set<DirectGrantEntity>().FirstOrDefaultAsync(g => g.GrantId == id, cancellationToken);
        if (grant is null)
            return Validation.Invalid($"Grant '{command.GrantId}' does not exist.");

        _db.Remove(grant);
        _audit.Record(new AuditEvent(
            IamAuditActions.GrantRevoked, $"{grant.SubjectKind}:{grant.SubjectId}",
            Details(("permission", grant.PermissionId), ("grant", id.ToString("D")))));
        await _db.SaveChangesAsync(cancellationToken);
        return Unit.Default;
    }

    // ---- shared ----------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Replaces the role's permission rows. Anti-escalation for every existing assignee: the grants each added permission gives
    /// through each assignment must be covered by the actor's own grants.
    /// </summary>
    private async Task<Either<Exception, (IReadOnlyList<string> Added, IReadOnlyList<string> Removed)>> ChangeRolePermissionsAsync(
        RoleEntity role, IReadOnlyList<PermissionDescriptor> target, CancellationToken cancellationToken)
    {
        var current = await _db.Set<RolePermission>().Where(p => p.RoleId == role.RoleId).ToListAsync(cancellationToken);
        var currentIds = current.Select(p => p.PermissionId).ToHashSet(StringComparer.Ordinal);
        var targetIds = target.Select(p => p.Id.Value).ToHashSet(StringComparer.Ordinal);
        var added = target.Where(p => !currentIds.Contains(p.Id.Value)).ToArray();
        var removed = current.Where(p => !targetIds.Contains(p.PermissionId)).Select(p => p.PermissionId).ToArray();

        if (added.Length > 0)
        {
            if (await EnsureHeldAsync(added, cancellationToken) is { } notHeld)
                return notHeld;

            var assignments = await _db.Set<RoleAssignmentEntity>().AsNoTracking().Where(a => a.RoleId == role.RoleId).ToListAsync(cancellationToken);
            var source = new AccessSource(
                [new RoleDefinition(role.RoleId, [.. added.Select(p => p.Id)])],
                [.. assignments.Select(a => new RoleAssignment(a.AssignmentId.ToString("D"), a.RoleId, ScopeJson.Deserialize(a.Scope), ScopeJson.DeserializeRestrictions(a.Restrictions)))],
                [],
                null);
            if (await EnsureCoveredAsync(GrantNormalizer.Normalize(source, _registry).Grants, cancellationToken) is { } escalation)
                return escalation;
        }

        foreach (var row in current.Where(p => !targetIds.Contains(p.PermissionId)))
            _db.Remove(row);
        foreach (var permission in added)
            _db.Add(new RolePermission { RoleId = role.RoleId, PermissionId = permission.Id.Value });
        role.UpdatedAt = _clock.GetUtcNow();
        return ((IReadOnlyList<string>)[.. added.Select(p => p.Id.Value)], removed);
    }

    private async Task<Either<Exception, RoleTemplateProposal>> PendingProposalAsync(string proposalId, CancellationToken cancellationToken)
    {
        if (!Guid.TryParse(proposalId, out var id))
            return Validation.Invalid($"'{proposalId}' is not a proposal id.");
        var proposal = await _db.Set<RoleTemplateProposal>().FirstOrDefaultAsync(p => p.Id == id, cancellationToken);
        if (proposal is null)
            return Validation.Invalid($"Proposal '{proposalId}' does not exist.");
        if (proposal.Status != ProposalStatus.Pending)
            return Validation.Invalid($"Proposal '{proposalId}' is already {proposal.Status.ToString().ToLowerInvariant()}.");
        return proposal;
    }

    private async Task<IReadOnlyList<PermissionDescriptor>> RolePermissionsAsync(string roleId, CancellationToken cancellationToken)
    {
        var ids = await _db.Set<RolePermission>().AsNoTracking().Where(p => p.RoleId == roleId).Select(p => p.PermissionId).ToListAsync(cancellationToken);
        return [.. ids
            .Select(raw => ScopeJson.TryParsePermission(raw, out var id) ? _registry.Find(id).IfNoneUnsafe((PermissionDescriptor?)null) : null)
            .OfType<PermissionDescriptor>()];
    }

    /// <summary>Each id well formed, registered in this host and active in the catalog (not <c>Missing</c>); duplicates are ignored.</summary>
    private async Task<Either<Exception, IReadOnlyList<PermissionDescriptor>>> ResolvePermissionsAsync(IReadOnlyList<string>? ids, CancellationToken cancellationToken)
    {
        var distinct = (ids ?? []).Distinct(StringComparer.Ordinal).ToArray();
        var resolved = new List<PermissionDescriptor>();
        foreach (var raw in distinct)
        {
            if (raw is null || !ScopeJson.TryParsePermission(raw, out var id))
                return Validation.Invalid("A permission id is malformed.");
            if (_registry.Find(id).IfNoneUnsafe((PermissionDescriptor?)null) is not { } descriptor)
                return Validation.Invalid($"Permission '{raw}' is not registered.");
            resolved.Add(descriptor);
        }

        var active = await _db.Set<CatalogPermission>().AsNoTracking()
            .Where(p => distinct.Contains(p.PermissionId) && p.Status == CatalogStatus.Active)
            .Select(p => p.PermissionId)
            .ToListAsync(cancellationToken);
        if (distinct.FirstOrDefault(id => !active.Contains(id)) is { } inactive)
            return Validation.Invalid($"Permission '{inactive}' is not an active catalog permission.");

        return resolved;
    }

    private async Task<Exception?> RequireAsync(PermissionDescriptor permission, CancellationToken cancellationToken)
        => (await _authorizer.For(permission).EnsureGrantedAsync(cancellationToken)).Failed(out var denied, out _) ? denied : null;

    /// <summary>The actor holds at least one grant of each permission (any scope).</summary>
    private async Task<Exception?> EnsureHeldAsync(IEnumerable<PermissionDescriptor> permissions, CancellationToken cancellationToken)
    {
        foreach (var permission in permissions)
        {
            if ((await ActorGrantsAsync(permission, cancellationToken)).Failed(out var error, out var held))
                return error;
            if (held.Count == 0)
                return new PermissionDeniedException(permission.Id);
        }

        return null;
    }

    /// <summary>
    /// Anti-escalation (DEC-17, no administrator exemption): when the change results in effective grants, the actor needs
    /// <c>iam.access.manage</c>, and each resulting grant must be covered by one of the actor's own effective grants.
    /// </summary>
    private async Task<Exception?> EnsureCoveredAsync(IReadOnlyList<Grant> resulting, CancellationToken cancellationToken)
    {
        if (resulting.Count == 0)
            return null;
        if (await RequireAsync(ManageAccess.Descriptor, cancellationToken) is { } denied)
            return denied;

        foreach (var group in resulting.GroupBy(g => g.Permission))
        {
            if (_registry.Find(group.Key).IfNoneUnsafe((PermissionDescriptor?)null) is not { } descriptor)
                return new PermissionDeniedException(group.Key);

            if ((await ActorGrantsAsync(descriptor, cancellationToken)).Failed(out var error, out var grants))
                return error;
            if (group.Any(wanted => !grants.Any(own => AntiEscalation.Covers(own, wanted))))
                return new PermissionDeniedException(group.Key);
        }

        return null;
    }

    private async Task<Either<Exception, IReadOnlyList<Grant>>> ActorGrantsAsync(PermissionDescriptor permission, CancellationToken cancellationToken)
    {
        if ((await _authorizer.For(permission).GetAccessAsync(cancellationToken)).Failed(out var accessError, out var access))
            return accessError;
        return await access.GetGrantsAsync(cancellationToken);
    }

    private static string Ids(IEnumerable<PermissionDescriptor> permissions) => Ids(permissions.Select(p => p.Id.Value));

    private static string Ids(IEnumerable<string> permissions) => string.Join(",", permissions.Order(StringComparer.Ordinal));

    private static IReadOnlyDictionary<string, string> Details(params (string Key, string Value)[] details)
        => details.ToDictionary(d => d.Key, d => d.Value, StringComparer.Ordinal);
}

/// <summary>The success actions IAM management records (one per change).</summary>
internal static class IamAuditActions
{
    public const string RoleCreated = "iam.role.created";
    public const string RolePermissionsUpdated = "iam.role.permissions-updated";
    public const string ProposalApplied = "iam.role-template.proposal-applied";
    public const string ProposalDismissed = "iam.role-template.proposal-dismissed";
    public const string RoleAssigned = "iam.role.assigned";
    public const string AssignmentRevoked = "iam.role.assignment-revoked";
    public const string PermissionGranted = "iam.permission.granted";
    public const string GrantRevoked = "iam.permission.grant-revoked";
    public const string BootstrapRoleAssigned = "iam.bootstrap.role-assigned";
    public const string BootstrapPermissionGranted = "iam.bootstrap.permission-granted";
}

/// <summary>The coverage rule of anti-escalation and of DEC-03 subsets.</summary>
internal static class AntiEscalation
{
    /// <summary><paramref name="own"/> covers <paramref name="wanted"/>: same permission and, per dimension, <c>Unrestricted</c> or a superset.</summary>
    public static bool Covers(Grant own, Grant wanted)
        => own.Permission == wanted.Permission
           && wanted.Constraints.All(c => own.Constraints.TryGetValue(c.Key, out var held) && Covers(held, c.Value))
           && own.Constraints.Keys.All(wanted.Constraints.ContainsKey);

    public static bool Covers(ScopeConstraint held, ScopeConstraint wanted) => (held, wanted) switch
    {
        (ScopeConstraint.Unrestricted, _) => true,
        (ScopeConstraint.Values h, ScopeConstraint.Values w) => w.Items.All(h.Items.Contains),
        _ => false
    };
}

/// <summary>Write validation: every failure is a <see cref="ValidationException"/> (reason <c>validation</c>).</summary>
internal static class Validation
{
    private static readonly string[] SubjectKinds = ["user", "service", "system"];

    public static ValidationException Invalid(string message) => new(message);

    public static ValidationException? RoleId(string? roleId)
        => string.IsNullOrWhiteSpace(roleId) || roleId.Length > 200 ? Invalid("A role id must be 1–200 characters.") : null;

    public static ValidationException? DisplayName(string? name)
        => string.IsNullOrWhiteSpace(name) || name.Length > 400 ? Invalid("A display name must be 1–400 characters.") : null;

    public static ValidationException? Subject(SubjectRef? subject)
    {
        if (subject is null || !SubjectKinds.Contains(subject.Kind, StringComparer.Ordinal))
            return Invalid("A subject kind must be 'user', 'service' or 'system'.");
        return string.IsNullOrEmpty(subject.Id) || subject.Id.Length > 400 ? Invalid("A subject id must be 1–400 characters.") : null;
    }

    /// <summary>Each dimension is either a non-empty set of values or explicitly unrestricted, never both.</summary>
    public static Either<Exception, IReadOnlyDictionary<string, ScopeConstraint>> Scope(ScopeDto? scope, string what)
    {
        var result = new Dictionary<string, ScopeConstraint>(StringComparer.Ordinal);
        foreach (var (dimension, value) in scope?.Dimensions ?? new Dictionary<string, ScopeValueDto>())
        {
            if (string.IsNullOrWhiteSpace(dimension) || value is null)
                return Invalid($"The {what} has an empty dimension.");
            if (value.Unrestricted)
            {
                if (value.Values is { Count: > 0 })
                    return Invalid($"Dimension '{dimension}' of the {what} is both unrestricted and restricted to values.");
                result[dimension] = new ScopeConstraint.Unrestricted();
                continue;
            }

            if (value.Values is not { Count: > 0 } values || values.Any(v => v is null))
                return Invalid($"Dimension '{dimension}' of the {what} needs at least one value, or unrestricted.");
            result[dimension] = new ScopeConstraint.Values(values.ToHashSet(StringComparer.Ordinal));
        }

        return result;
    }

    /// <summary>A rejecting normalization diagnostic as a validation failure.</summary>
    public static ValidationException? Rejected(NormalizationResult result, params GrantDiagnosticKind[] kinds)
        => result.Diagnostics.FirstOrDefault(d => kinds.Contains(d.Kind)) is { } diagnostic ? Invalid(diagnostic.Message) : null;
}
