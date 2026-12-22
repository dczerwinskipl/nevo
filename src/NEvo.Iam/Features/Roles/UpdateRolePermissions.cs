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

/// <summary>
/// Replaces the permissions of a non-system role (<c>iam.roles.manage</c>). Every grant it adds to an existing assignee must be
/// covered by the actor's own grants, and then the actor also needs <c>iam.access.manage</c>.
/// </summary>
[RequirePermission<ManageRoles>]
public sealed record UpdateRolePermissions(string RoleId, IReadOnlyList<string> Permissions) : Command;

[Audited(Operation)]
[Transactional(StoreKey = IamPersistence.StoreKey)]
internal sealed class UpdateRolePermissionsHandler(
    IamDbContext db, IAuditLog audit, AntiEscalationGuard guard, CatalogPermissions catalog, RolePermissionChange change) : ICommandHandler<UpdateRolePermissions>
{
    private readonly IamDbContext _db = Check.Null(db);
    private readonly IAuditLog _audit = Check.Null(audit);
    private readonly AntiEscalationGuard _guard = Check.Null(guard);
    private readonly CatalogPermissions _catalog = Check.Null(catalog);
    private readonly RolePermissionChange _change = Check.Null(change);

    internal const string Operation = "iam.roles.update-permissions";
    internal const string Action = "iam.role.permissions-updated";

    public async Task<Either<Exception, Unit>> HandleAsync(UpdateRolePermissions message, IMessageContext messageContext, CancellationToken cancellationToken)
    {
        if (await _guard.RequireAsync(ManageRoles.Descriptor, cancellationToken) is { } denied)
            return denied;

        Check.Null(message);
        var role = await _db.Set<RoleEntity>().FirstOrDefaultAsync(r => r.RoleId == message.RoleId, cancellationToken);
        if (role is null)
            return IamValidation.Invalid($"Role '{message.RoleId}' does not exist.");
        if (role.IsSystem)
            return IamValidation.Invalid($"Role '{role.RoleId}' is a system role: its permissions change only through its template proposals.");

        if ((await _catalog.ResolveAsync(message.Permissions, cancellationToken)).Failed(out var permissionsError, out var permissions))
            return permissionsError;

        if ((await _change.ApplyAsync(role, permissions, cancellationToken)).Failed(out var changeError, out var changed))
            return changeError;

        _audit.Record(new AuditEvent(Action, role.RoleId,
            AuditDetails.Of(("added", AuditDetails.Ids(changed.Added)), ("removed", AuditDetails.Ids(changed.Removed)))));
        await _db.SaveChangesAsync(cancellationToken);
        return Unit.Default;
    }
}
