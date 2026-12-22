using NEvo.Audit;
using NEvo.Authorization;
using NEvo.Authorization.Extensibility;
using NEvo.Core;
using NEvo.Iam.Features;
using NEvo.Iam.Management;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Commands;
using NEvo.Messaging.Transactions;

namespace NEvo.Iam;

/// <summary>
/// Assigns a role to a subject within a scope, optionally narrowed per permission (<c>iam.access.manage</c>). Every resulting
/// effective grant must be covered by one of the actor's own effective grants.
/// </summary>
[RequirePermission<ManageAccess>]
public sealed record AssignRole(SubjectRef Subject, string RoleId, ScopeDto Scope, IReadOnlyDictionary<string, ScopeDto>? Restrictions) : Command;

[Audited(Operation)]
[Transactional(StoreKey = IamPersistence.StoreKey)]
internal sealed class AssignRoleHandler(
    IamDbContext db, IAuditLog audit, AntiEscalationGuard guard, CatalogPermissions catalog, IPermissionRegistry registry, TimeProvider clock)
    : ICommandHandler<AssignRole>
{
    private readonly IamDbContext _db = Check.Null(db);
    private readonly IAuditLog _audit = Check.Null(audit);
    private readonly AntiEscalationGuard _guard = Check.Null(guard);
    private readonly CatalogPermissions _catalog = Check.Null(catalog);
    private readonly IPermissionRegistry _registry = Check.Null(registry);
    private readonly TimeProvider _clock = Check.Null(clock);

    internal const string Operation = "iam.access.assign-role";
    internal const string Action = "iam.role.assigned";

    public async Task<Either<Exception, Unit>> HandleAsync(AssignRole message, IMessageContext messageContext, CancellationToken cancellationToken)
    {
        if (await _guard.RequireAsync(ManageAccess.Descriptor, cancellationToken) is { } denied)
            return denied;

        Check.Null(message);
        if (IamValidation.Subject(message.Subject) is { } invalidSubject)
            return invalidSubject;

        // The role first: a change of its permissions or assignments from here on fails the advance below (§7d).
        var role = await RoleRevision.ReadAsync(_db, message.RoleId, cancellationToken);
        if (role is null)
            return IamValidation.Invalid($"Role '{message.RoleId}' does not exist.");

        // Fail closed: every stored permission of the role must resolve here, or its grants would escape anti-escalation.
        if ((await _catalog.OfRoleAsync(role.RoleId, cancellationToken)).Failed(out var rolePermissionsError, out var rolePermissions))
            return rolePermissionsError;
        if (IamValidation.Scope(message.Scope, "scope").Failed(out var scopeError, out var scope))
            return scopeError;

        // DEC-04: every scope dimension must be declared by a permission of the role.
        var declared = rolePermissions.SelectMany(p => p.Dimensions.Select(d => d.Id)).ToHashSet(StringComparer.Ordinal);
        var undeclared = scope.Keys.Where(d => !declared.Contains(d)).Order(StringComparer.Ordinal).ToArray();
        if (undeclared.Length > 0)
            return IamValidation.Invalid($"No permission of role '{role.RoleId}' declares the scope dimension(s) {string.Join(", ", undeclared)}.");

        if (Restrictions(message, role.RoleId, rolePermissions, scope).Failed(out var restrictionError, out var restrictions))
            return restrictionError;

        // Anti-escalation on the grants the assignment results in, computed as the access provider would.
        var assignmentId = Guid.NewGuid();
        var candidate = new RoleAssignment(assignmentId.ToString("D"), role.RoleId, scope, restrictions);
        var normalized = GrantNormalizer.Normalize(
            new AccessSource([new RoleDefinition(role.RoleId, [.. rolePermissions.Select(p => p.Id)])], [candidate], [], null), _registry);
        if (IamValidation.Rejected(normalized, GrantDiagnosticKind.UnparseableValue, GrantDiagnosticKind.RestrictionNotSubset, GrantDiagnosticKind.UnknownPermission) is { } rejected)
            return rejected;
        if (await _guard.EnsureCoveredAsync(normalized.Grants, cancellationToken) is { } escalation)
            return escalation;
        if ((await RoleRevision.AdvanceAsync(_db, role, cancellationToken)).Failed(out var conflict, out _))
            return conflict;

        var subject = message.Subject;
        var storedScope = ScopeJson.Serialize(scope);
        var storedRestrictions = ScopeJson.SerializeRestrictions(restrictions);
        _db.Add(new RoleAssignmentEntity
        {
            AssignmentId = assignmentId,
            SubjectKind = subject.Kind,
            SubjectId = subject.Id,
            RoleId = role.RoleId,
            Scope = storedScope,
            Restrictions = storedRestrictions,
            Provenance = IamManagement.Provenance,
            CreatedAt = _clock.GetUtcNow()
        });
        _audit.Record(new AuditEvent(Action, subject.ToString(), AuditDetails.Of(
            ("role", role.RoleId), ("assignment", assignmentId.ToString("D")), ("scope", storedScope), ("restrictions", storedRestrictions))));
        await _db.SaveChangesAsync(cancellationToken);
        return Unit.Default;
    }

    /// <summary>DEC-04: a restriction constrains only dimensions its permission declares; DEC-03: it only narrows the scope.</summary>
    private static Either<Exception, IReadOnlyDictionary<PermissionId, IReadOnlyDictionary<string, ScopeConstraint>>> Restrictions(
        AssignRole message, string roleId, IReadOnlyList<PermissionDescriptor> rolePermissions, IReadOnlyDictionary<string, ScopeConstraint> scope)
    {
        var restrictions = new Dictionary<PermissionId, IReadOnlyDictionary<string, ScopeConstraint>>();
        foreach (var (raw, restriction) in message.Restrictions ?? new Dictionary<string, ScopeDto>())
        {
            var permission = rolePermissions.FirstOrDefault(p => p.Id.Value == raw);
            if (permission is null)
                return IamValidation.Invalid($"The restriction names '{raw}', which is not a permission of role '{roleId}'.");

            if (IamValidation.Scope(restriction, $"restriction of '{raw}'").Failed(out var restrictionError, out var restricted))
                return restrictionError;

            foreach (var (dimension, constraint) in restricted)
            {
                if (permission.Dimensions.All(d => d.Id != dimension))
                    return IamValidation.Invalid($"Permission '{raw}' does not declare dimension '{dimension}'.");
                if (!scope.TryGetValue(dimension, out var scoped) || !AntiEscalationGuard.Covers(scoped, constraint))
                    return IamValidation.Invalid($"The restriction of '{raw}' on dimension '{dimension}' is not a subset of the assignment scope.");
            }

            restrictions[permission.Id] = restricted;
        }

        return restrictions;
    }
}
