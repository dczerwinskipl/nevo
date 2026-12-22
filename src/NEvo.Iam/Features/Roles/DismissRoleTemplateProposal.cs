using NEvo.Audit;
using NEvo.Core;
using NEvo.Authorization;
using NEvo.Iam.Features;
using NEvo.Iam.Management;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Commands;
using NEvo.Messaging.Transactions;

namespace NEvo.Iam;

/// <summary>Dismisses a pending role template proposal (<c>iam.roles.manage</c>); the role is unchanged.</summary>
[RequirePermission<ManageRoles>]
public sealed record DismissRoleTemplateProposal(string ProposalId) : Command;

[Audited(Operation)]
[Transactional(StoreKey = IamPersistence.StoreKey)]
internal sealed class DismissRoleTemplateProposalHandler(IamDbContext db, IAuditLog audit, AntiEscalationGuard guard, TimeProvider clock)
    : ICommandHandler<DismissRoleTemplateProposal>
{
    private readonly IamDbContext _db = Check.Null(db);
    private readonly IAuditLog _audit = Check.Null(audit);
    private readonly AntiEscalationGuard _guard = Check.Null(guard);
    private readonly TimeProvider _clock = Check.Null(clock);

    internal const string Operation = "iam.role-template-proposals.dismiss";
    internal const string Action = "iam.role-template.proposal-dismissed";

    public async Task<Either<Exception, Unit>> HandleAsync(DismissRoleTemplateProposal message, IMessageContext messageContext, CancellationToken cancellationToken)
    {
        if (await _guard.RequireAsync(ManageRoles.Descriptor, cancellationToken) is { } denied)
            return denied;

        Check.Null(message);
        if ((await PendingProposals.FindAsync(_db, message.ProposalId, cancellationToken)).Failed(out var proposalError, out var proposal))
            return proposalError;

        proposal.Status = ProposalStatus.Dismissed;
        proposal.ResolvedAt = _clock.GetUtcNow();
        _audit.Record(new AuditEvent(Action, proposal.RoleId, AuditDetails.Of(
            ("proposal", proposal.Id.ToString("D")), ("template", proposal.TemplateId), ("version", proposal.TemplateHash))));
        return await PendingProposals.SaveResolutionAsync(_db, proposal, cancellationToken);
    }
}
