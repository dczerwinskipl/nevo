using Microsoft.EntityFrameworkCore;
using NEvo.Audit;
using NEvo.Authorization;
using NEvo.Core;
using NEvo.Iam.Features;
using NEvo.Iam.Identity.Features;
using NEvo.Iam.Management;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Commands;
using NEvo.Messaging.Transactions;

namespace NEvo.Iam.Identity;

/// <summary>
/// Deletes an account (<c>iam.accounts.manage</c>) with its role assignments and direct grants, and revokes its tokens. Not the last
/// administrator.
/// </summary>
[RequirePermission<ManageAccounts>]
public sealed record DeleteAccount(string AccountId) : Command;

[Audited(Operation)]
[Transactional(StoreKey = IamPersistence.StoreKey)]
internal sealed class DeleteAccountHandler(
    AccountAccess accounts, IAuditLog audit, AntiEscalationGuard guard, PrincipalGuard principals, IamDbContext db)
    : ICommandHandler<DeleteAccount>
{
    internal const string Operation = "iam.accounts.delete";
    internal const string Action = "account.deleted";

    public async Task<Either<Exception, Unit>> HandleAsync(DeleteAccount message, IMessageContext messageContext, CancellationToken cancellationToken)
    {
        if (await guard.RequireAsync(ManageAccounts.Descriptor, cancellationToken) is { } denied)
            return denied;

        Check.Null(message);
        // §7d: every role whose assignees change is read before the check that depends on them.
        var roleIds = await db.Set<RoleAssignmentEntity>().AsNoTracking()
            .Where(a => a.SubjectKind == PrincipalGuard.User && a.SubjectId == message.AccountId)
            .Select(a => a.RoleId).Distinct().ToListAsync(cancellationToken);
        var roles = new List<RoleEntity>();
        foreach (var roleId in roleIds.Where(r => r != IamDefinitions.AdministratorTemplateId).Order(StringComparer.Ordinal))
        {
            if (await RoleRevision.ReadAsync(db, roleId, cancellationToken) is { } role)
                roles.Add(role);
        }

        if ((await accounts.ManageableAsync(message.AccountId, cancellationToken)).Failed(out var error, out var user))
            return error;
        // Advances iam-administrator when the account holds it.
        if ((await principals.EnsureNotLastAdministratorAsync(PrincipalGuard.User, user.Id, cancellationToken)).Failed(out var refused, out _))
            return refused;
        foreach (var role in roles)
        {
            if ((await RoleRevision.AdvanceAsync(db, role, cancellationToken)).Failed(out var conflict, out _))
                return conflict;
        }

        var target = AccountAccess.Target(user.Id);
        var assignments = await db.Set<RoleAssignmentEntity>()
            .Where(a => a.SubjectKind == PrincipalGuard.User && a.SubjectId == user.Id).ToListAsync(cancellationToken);
        var grants = await db.Set<DirectGrantEntity>()
            .Where(g => g.SubjectKind == PrincipalGuard.User && g.SubjectId == user.Id).ToListAsync(cancellationToken);
        foreach (var assignment in assignments)
        {
            db.Remove(assignment);
            audit.Record(new AuditEvent(RevokeAssignmentHandler.Action, target,
                AuditDetails.Of(("role", assignment.RoleId), ("assignment", assignment.AssignmentId.ToString("D")))));
        }

        foreach (var grant in grants)
        {
            db.Remove(grant);
            audit.Record(new AuditEvent(RevokeGrantHandler.Action, target,
                AuditDetails.Of(("permission", grant.PermissionId), ("grant", grant.GrantId.ToString("D")))));
        }

        await db.SaveChangesAsync(cancellationToken);
        await accounts.RevokeAsync(user, cancellationToken);
        AccountAccess.Ensure(await accounts.Users.DeleteAsync(user));
        audit.Record(new AuditEvent(Action, target));
        return Unit.Default;
    }
}
