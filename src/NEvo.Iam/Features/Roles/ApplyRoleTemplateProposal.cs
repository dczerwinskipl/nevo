using System.Text.Json;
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

/// <summary>Applies a pending role template proposal to its role (<c>iam.roles.manage</c>), with the rule of <see cref="UpdateRolePermissions"/>.</summary>
[RequirePermission<ManageRoles>]
public sealed record ApplyRoleTemplateProposal(string ProposalId) : Command;

[Audited(Operation)]
[Transactional(StoreKey = IamPersistence.StoreKey)]
internal sealed class ApplyRoleTemplateProposalHandler(
    IamDbContext db, IAuditLog audit, AntiEscalationGuard guard, CatalogPermissions catalog, RolePermissionChange change, TimeProvider clock)
    : ICommandHandler<ApplyRoleTemplateProposal>
{
    private readonly IamDbContext _db = Check.Null(db);
    private readonly IAuditLog _audit = Check.Null(audit);
    private readonly AntiEscalationGuard _guard = Check.Null(guard);
    private readonly CatalogPermissions _catalog = Check.Null(catalog);
    private readonly RolePermissionChange _change = Check.Null(change);
    private readonly TimeProvider _clock = Check.Null(clock);

    internal const string Operation = "iam.role-template-proposals.apply";
    internal const string Action = "iam.role-template.proposal-applied";

    public async Task<Either<Exception, Unit>> HandleAsync(ApplyRoleTemplateProposal message, IMessageContext messageContext, CancellationToken cancellationToken)
    {
        if (await _guard.RequireAsync(ManageRoles.Descriptor, cancellationToken) is { } denied)
            return denied;

        Check.Null(message);
        if ((await PendingProposals.FindAsync(_db, message.ProposalId, cancellationToken)).Failed(out var proposalError, out var proposal))
            return proposalError;

        var role = await _db.Set<RoleEntity>().FirstOrDefaultAsync(r => r.RoleId == proposal.RoleId, cancellationToken);
        if (role is null || role.TemplateId != proposal.TemplateId)
            return IamValidation.Invalid($"The role of proposal '{message.ProposalId}' no longer exists or is no longer created from template '{proposal.TemplateId}'.");

        var proposed = JsonSerializer.Deserialize<string[]>(proposal.Permissions) ?? [];
        if ((await _catalog.ResolveAsync(proposed, cancellationToken)).Failed(out var permissionsError, out var permissions))
            return permissionsError;

        if ((await _change.ApplyAsync(role, permissions, cancellationToken)).Failed(out var changeError, out var changed))
            return changeError;

        var previous = role.TemplateHash ?? string.Empty;
        role.DisplayName = proposal.DisplayName;
        role.TemplateHash = proposal.TemplateHash;
        proposal.Status = ProposalStatus.Applied;
        proposal.ResolvedAt = _clock.GetUtcNow();

        _audit.Record(new AuditEvent(Action, role.RoleId, AuditDetails.Of(
            ("proposal", proposal.Id.ToString("D")), ("template", proposal.TemplateId), ("version", proposal.TemplateHash),
            ("previousVersion", previous), ("added", AuditDetails.Ids(changed.Added)), ("removed", AuditDetails.Ids(changed.Removed)))));
        await _db.SaveChangesAsync(cancellationToken);
        return Unit.Default;
    }
}
