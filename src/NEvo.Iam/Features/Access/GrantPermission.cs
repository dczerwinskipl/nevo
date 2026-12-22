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

/// <summary>Grants one permission directly to a subject (<c>iam.access.manage</c>); the grant must be covered by the actor's own grants.</summary>
[RequirePermission<ManageAccess>]
public sealed record GrantPermission(SubjectRef Subject, string Permission, ScopeDto Scope) : Command;

[Audited(Operation)]
[Transactional(StoreKey = IamPersistence.StoreKey)]
internal sealed class GrantPermissionHandler(
    IamDbContext db, IAuditLog audit, AntiEscalationGuard guard, CatalogPermissions catalog, IPermissionRegistry registry, TimeProvider clock)
    : ICommandHandler<GrantPermission>
{
    private readonly IamDbContext _db = Check.Null(db);
    private readonly IAuditLog _audit = Check.Null(audit);
    private readonly AntiEscalationGuard _guard = Check.Null(guard);
    private readonly CatalogPermissions _catalog = Check.Null(catalog);
    private readonly IPermissionRegistry _registry = Check.Null(registry);
    private readonly TimeProvider _clock = Check.Null(clock);

    internal const string Operation = "iam.access.grant-permission";
    internal const string Action = "iam.permission.granted";

    public async Task<Either<Exception, Unit>> HandleAsync(GrantPermission message, IMessageContext messageContext, CancellationToken cancellationToken)
    {
        if (await _guard.RequireAsync(ManageAccess.Descriptor, cancellationToken) is { } denied)
            return denied;

        Check.Null(message);
        if (IamValidation.Subject(message.Subject) is { } invalidSubject)
            return invalidSubject;

        if ((await _catalog.ResolveAsync([message.Permission], cancellationToken)).Failed(out var resolvedError, out var resolved))
            return resolvedError;
        var permission = resolved[0];

        if (IamValidation.Scope(message.Scope, "scope").Failed(out var scopeError, out var scope))
            return scopeError;

        // DEC-04: exactly the declared dimensions; an undeclared one is rejected, a missing one would grant nothing.
        var declared = permission.Dimensions.Select(d => d.Id).ToHashSet(StringComparer.Ordinal);
        if (scope.Keys.FirstOrDefault(d => !declared.Contains(d)) is { } undeclared)
            return IamValidation.Invalid($"Permission '{permission.Id}' does not declare dimension '{undeclared}'.");
        if (declared.FirstOrDefault(d => !scope.ContainsKey(d)) is { } missing)
            return IamValidation.Invalid($"Permission '{permission.Id}' declares dimension '{missing}'; the grant must constrain it (values or unrestricted).");

        // Anti-escalation on the grant as the access provider would normalize it.
        var grantId = Guid.NewGuid();
        var normalized = GrantNormalizer.Normalize(
            new AccessSource([], [], [new Grant(permission.Id, scope, new GrantProvenance("direct-grant", null, grantId.ToString("D")))], null), _registry);
        if (IamValidation.Rejected(normalized, Enum.GetValues<GrantDiagnosticKind>()) is { } rejected)
            return rejected;
        if (await _guard.EnsureCoveredAsync(normalized.Grants, cancellationToken) is { } escalation)
            return escalation;

        var subject = message.Subject;
        var storedScope = ScopeJson.Serialize(scope);
        _db.Add(new DirectGrantEntity
        {
            GrantId = grantId,
            SubjectKind = subject.Kind,
            SubjectId = subject.Id,
            PermissionId = permission.Id.Value,
            Constraints = storedScope,
            Provenance = IamManagement.Provenance,
            CreatedAt = _clock.GetUtcNow()
        });
        _audit.Record(new AuditEvent(Action, subject.ToString(),
            AuditDetails.Of(("permission", permission.Id.Value), ("grant", grantId.ToString("D")), ("scope", storedScope))));
        await _db.SaveChangesAsync(cancellationToken);
        return Unit.Default;
    }
}
