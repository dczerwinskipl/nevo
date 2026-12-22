using Microsoft.EntityFrameworkCore;
using NEvo.Authorization;
using NEvo.Authorization.Extensibility;
using NEvo.Core;
using NEvo.Iam.Management;

namespace NEvo.Iam.Features;

/// <summary>
/// Replaces a role's permission rows; shared by <see cref="UpdateRolePermissions"/> and <see cref="ApplyRoleTemplateProposal"/>.
/// Anti-escalation for every existing assignee: the actor must hold each added permission, and the grants it gives through
/// each existing assignment must be covered by the actor's own grants. The role comes from <see cref="RoleRevision.ReadAsync"/>,
/// and its revision advances on every change, also one that only removes permissions or changes nothing (§7d).
/// </summary>
internal sealed class RolePermissionChange(IamDbContext db, AntiEscalationGuard guard, IPermissionRegistry registry, TimeProvider clock)
{
    private readonly IamDbContext _db = Check.Null(db);
    private readonly AntiEscalationGuard _guard = Check.Null(guard);
    private readonly IPermissionRegistry _registry = Check.Null(registry);
    private readonly TimeProvider _clock = Check.Null(clock);

    public async Task<Either<Exception, (IReadOnlyList<string> Added, IReadOnlyList<string> Removed)>> ApplyAsync(
        RoleEntity role, IReadOnlyList<PermissionDescriptor> target, CancellationToken cancellationToken)
    {
        Check.Null(role);
        Check.Null(target);

        var current = await _db.Set<RolePermission>().Where(p => p.RoleId == role.RoleId).ToListAsync(cancellationToken);
        var currentIds = current.Select(p => p.PermissionId).ToHashSet(StringComparer.Ordinal);
        var targetIds = target.Select(p => p.Id.Value).ToHashSet(StringComparer.Ordinal);
        var added = target.Where(p => !currentIds.Contains(p.Id.Value)).ToArray();
        var removed = current.Where(p => !targetIds.Contains(p.PermissionId)).ToArray();

        if (added.Length > 0)
        {
            if (await _guard.EnsureHeldAsync(added, cancellationToken) is { } notHeld)
                return notHeld;

            var assignments = await _db.Set<RoleAssignmentEntity>().AsNoTracking().Where(a => a.RoleId == role.RoleId).ToListAsync(cancellationToken);
            var source = new AccessSource(
                [new RoleDefinition(role.RoleId, [.. added.Select(p => p.Id)])],
                [.. assignments.Select(a => new RoleAssignment(a.AssignmentId.ToString("D"), a.RoleId, ScopeJson.Deserialize(a.Scope), ScopeJson.DeserializeRestrictions(a.Restrictions)))],
                [],
                null);
            if (await _guard.EnsureCoveredAsync(GrantNormalizer.Normalize(source, _registry).Grants, cancellationToken) is { } escalation)
                return escalation;
        }

        if ((await RoleRevision.AdvanceAsync(_db, role, cancellationToken)).Failed(out var conflict, out _))
            return conflict;

        foreach (var row in removed)
            _db.Remove(row);
        foreach (var permission in added)
            _db.Add(new RolePermission { RoleId = role.RoleId, PermissionId = permission.Id.Value });
        role.UpdatedAt = _clock.GetUtcNow();
        return ((IReadOnlyList<string>)[.. added.Select(p => p.Id.Value)], (IReadOnlyList<string>)[.. removed.Select(p => p.PermissionId)]);
    }
}

/// <summary>The pending-proposal lookup shared by <see cref="ApplyRoleTemplateProposal"/> and <see cref="DismissRoleTemplateProposal"/>.</summary>
internal static class PendingProposals
{
    public static async Task<Either<Exception, RoleTemplateProposal>> FindAsync(IamDbContext db, string proposalId, CancellationToken cancellationToken)
    {
        if (!Guid.TryParse(proposalId, out var id))
            return IamValidation.Invalid($"'{proposalId}' is not a proposal id.");
        var proposal = await db.Set<RoleTemplateProposal>().FirstOrDefaultAsync(p => p.Id == id, cancellationToken);
        if (proposal is null)
            return IamValidation.Invalid($"Proposal '{proposalId}' does not exist.");
        if (proposal.Status != ProposalStatus.Pending)
            return IamValidation.Invalid($"Proposal '{proposalId}' is already {proposal.Status.ToString().ToLowerInvariant()}.");
        return proposal;
    }
}
