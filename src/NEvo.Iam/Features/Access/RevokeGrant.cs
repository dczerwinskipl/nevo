using Microsoft.EntityFrameworkCore;
using NEvo.Audit;
using NEvo.Authorization;
using NEvo.Core;
using NEvo.Iam.Features;
using NEvo.Iam.Management;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Commands;
using NEvo.Messaging.Transactions;

namespace NEvo.Iam;

/// <summary>Revokes a direct grant (<c>iam.access.manage</c>).</summary>
[RequirePermission<ManageAccess>]
public sealed record RevokeGrant(string GrantId) : Command;

[Audited(Operation)]
[Transactional(StoreKey = IamPersistence.StoreKey)]
internal sealed class RevokeGrantHandler(IamDbContext db, IAuditLog audit, AntiEscalationGuard guard) : ICommandHandler<RevokeGrant>
{
    internal const string Operation = "iam.access.revoke-grant";
    internal const string Action = "iam.permission.grant-revoked";

    public async Task<Either<Exception, Unit>> HandleAsync(RevokeGrant message, IMessageContext messageContext, CancellationToken cancellationToken)
    {
        if (await guard.RequireAsync(ManageAccess.Descriptor, cancellationToken) is { } denied)
            return denied;

        Check.Null(message);
        if (!Guid.TryParse(message.GrantId, out var id))
            return IamValidation.Invalid($"'{message.GrantId}' is not a grant id.");
        var grant = await db.Set<DirectGrantEntity>().FirstOrDefaultAsync(g => g.GrantId == id, cancellationToken);
        if (grant is null)
            return IamValidation.Invalid($"Grant '{message.GrantId}' does not exist.");

        db.Remove(grant);
        audit.Record(new AuditEvent(Action, $"{grant.SubjectKind}:{grant.SubjectId}",
            AuditDetails.Of(("permission", grant.PermissionId), ("grant", id.ToString("D")))));
        await db.SaveChangesAsync(cancellationToken);
        return Unit.Default;
    }
}
