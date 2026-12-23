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
    private readonly IamDbContext _db = Check.Null(db);
    private readonly IAuditLog _audit = Check.Null(audit);
    private readonly AntiEscalationGuard _guard = Check.Null(guard);

    internal const string Operation = "iam.access.revoke-grant";
    internal const string Action = "iam.permission.grant-revoked";

    public async Task<Either<Exception, Unit>> HandleAsync(RevokeGrant message, IMessageContext messageContext, CancellationToken cancellationToken)
    {
        if (await _guard.RequireAsync(ManageAccess.Descriptor, cancellationToken) is { } denied)
            return denied;

        Check.Null(message);
        if (!Guid.TryParse(message.GrantId, out var id))
            return IamValidation.Invalid($"'{message.GrantId}' is not a grant id.");
        var grant = await _db.Set<DirectGrantEntity>().FirstOrDefaultAsync(g => g.GrantId == id, cancellationToken);
        if (grant is null)
            return IamValidation.Invalid($"Grant '{message.GrantId}' does not exist.");

        _db.Remove(grant);
        _audit.Record(new AuditEvent(Action, $"{grant.SubjectKind}:{grant.SubjectId}",
            AuditDetails.Of(("permission", grant.PermissionId), ("grant", id.ToString("D")))));
        await _db.SaveChangesAsync(cancellationToken);
        return Unit.Default;
    }
}
