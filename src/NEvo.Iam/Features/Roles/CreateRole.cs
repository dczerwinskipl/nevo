using Microsoft.EntityFrameworkCore;
using NEvo.Audit;
using NEvo.Core;
using NEvo.Authorization;
using NEvo.Iam.Features;
using NEvo.Iam.Management;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Commands;
using NEvo.Messaging.Transactions;

namespace NEvo.Iam;

/// <summary>Creates a role (<c>iam.roles.manage</c>). The actor must hold every permission it names.</summary>
[RequirePermission<ManageRoles>]
public sealed record CreateRole(string RoleId, string DisplayName, IReadOnlyList<string> Permissions) : Command;

/// <summary>
/// An audited operation in one coordinator transaction on <c>"nevo-iam"</c>. Every check runs before the first write, so a
/// failure changes nothing and is classified by the NEvo.Audit observer from the <c>Left</c>.
/// </summary>
[Audited(Operation)]
[Transactional(StoreKey = IamPersistence.StoreKey)]
internal sealed class CreateRoleHandler(
    IamDbContext db, IAuditLog audit, AntiEscalationGuard guard, CatalogPermissions catalog, TimeProvider clock) : ICommandHandler<CreateRole>
{
    private readonly IamDbContext _db = Check.Null(db);
    private readonly IAuditLog _audit = Check.Null(audit);
    private readonly AntiEscalationGuard _guard = Check.Null(guard);
    private readonly CatalogPermissions _catalog = Check.Null(catalog);
    private readonly TimeProvider _clock = Check.Null(clock);

    internal const string Operation = "iam.roles.create";
    internal const string Action = "iam.role.created";

    public async Task<Either<Exception, Unit>> HandleAsync(CreateRole message, IMessageContext messageContext, CancellationToken cancellationToken)
    {
        if (await _guard.RequireAsync(ManageRoles.Descriptor, cancellationToken) is { } denied)
            return denied;

        Check.Null(message);
        if (string.IsNullOrWhiteSpace(message.RoleId) || message.RoleId.Length > 200)
            return IamValidation.Invalid("A role id must be 1–200 characters.");
        if (string.IsNullOrWhiteSpace(message.DisplayName) || message.DisplayName.Length > 400)
            return IamValidation.Invalid("A display name must be 1–400 characters.");
        if (await _db.Set<RoleEntity>().AnyAsync(r => r.RoleId == message.RoleId, cancellationToken))
            return IamValidation.Invalid($"Role '{message.RoleId}' already exists.");

        if ((await _catalog.ResolveAsync(message.Permissions, cancellationToken)).Failed(out var permissionsError, out var permissions))
            return permissionsError;

        // Defining a role is a management operation too: the actor can only name what they hold (DEC-17).
        if (await _guard.EnsureHeldAsync(permissions, cancellationToken) is { } escalation)
            return escalation;

        var now = _clock.GetUtcNow();
        _db.Add(new RoleEntity { RoleId = message.RoleId, DisplayName = message.DisplayName, IsSystem = false, CreatedAt = now, UpdatedAt = now });
        foreach (var permission in permissions)
            _db.Add(new RolePermission { RoleId = message.RoleId, PermissionId = permission.Id.Value });

        _audit.Record(new AuditEvent(Action, message.RoleId,
            AuditDetails.Of(("displayName", message.DisplayName), ("permissions", AuditDetails.Ids(permissions)))));
        await _db.SaveChangesAsync(cancellationToken);
        return Unit.Default;
    }
}
