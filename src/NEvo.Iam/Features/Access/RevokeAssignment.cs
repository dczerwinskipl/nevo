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

/// <summary>Revokes a role assignment (<c>iam.access.manage</c>).</summary>
[RequirePermission<ManageAccess>]
public sealed record RevokeAssignment(string AssignmentId) : Command;

[Audited(Operation)]
[Transactional(StoreKey = IamPersistence.StoreKey)]
internal sealed class RevokeAssignmentHandler(IamDbContext db, IAuditLog audit, AntiEscalationGuard guard) : ICommandHandler<RevokeAssignment>
{
    private readonly IamDbContext _db = Check.Null(db);
    private readonly IAuditLog _audit = Check.Null(audit);
    private readonly AntiEscalationGuard _guard = Check.Null(guard);

    internal const string Operation = "iam.access.revoke-assignment";
    internal const string Action = "iam.role.assignment-revoked";

    public async Task<Either<Exception, Unit>> HandleAsync(RevokeAssignment message, IMessageContext messageContext, CancellationToken cancellationToken)
    {
        if (await _guard.RequireAsync(ManageAccess.Descriptor, cancellationToken) is { } denied)
            return denied;

        Check.Null(message);
        if (!Guid.TryParse(message.AssignmentId, out var id))
            return IamValidation.Invalid($"'{message.AssignmentId}' is not an assignment id.");
        var assignment = await _db.Set<RoleAssignmentEntity>().FirstOrDefaultAsync(a => a.AssignmentId == id, cancellationToken);
        if (assignment is null)
            return IamValidation.Invalid($"Assignment '{message.AssignmentId}' does not exist.");

        _db.Remove(assignment);
        _audit.Record(new AuditEvent(Action, $"{assignment.SubjectKind}:{assignment.SubjectId}",
            AuditDetails.Of(("role", assignment.RoleId), ("assignment", id.ToString("D")))));
        await _db.SaveChangesAsync(cancellationToken);
        return Unit.Default;
    }
}
