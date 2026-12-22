using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using NEvo.Authorization;
using NEvo.Core;
using NEvo.Iam.Features;
using NEvo.Iam.Management;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Queries;

namespace NEvo.Iam;

/// <summary>The roles with their permissions and pending template proposals (<c>iam.roles.read</c>).</summary>
[RequirePermission<ReadRoles>]
public sealed record GetRoles() : Query<IReadOnlyList<RoleDto>>;

public sealed record RoleDto(
    string RoleId,
    string DisplayName,
    IReadOnlyList<string> Permissions,
    string? TemplateId,
    bool IsSystem,
    IReadOnlyList<RoleTemplateProposalDto> PendingProposals);

public sealed record RoleTemplateProposalDto(string ProposalId, string TemplateId, string DisplayName, IReadOnlyList<string> Permissions, DateTimeOffset CreatedAt);

internal sealed class GetRolesHandler(IamReadSide reads) : IQueryHandler<GetRoles, IReadOnlyList<RoleDto>>
{
    private readonly IamReadSide _reads = Check.Null(reads);

    public Task<Either<Exception, IReadOnlyList<RoleDto>>> HandleAsync(GetRoles query, IMessageContext messageContext, CancellationToken cancellationToken)
        => _reads.ReadAsync<IReadOnlyList<RoleDto>>(ReadRoles.Descriptor, async db =>
        {
            var roles = await db.Set<RoleEntity>().ToListAsync(cancellationToken);
            var permissions = await db.Set<RolePermission>().ToListAsync(cancellationToken);
            var proposals = await db.Set<RoleTemplateProposal>().Where(p => p.Status == ProposalStatus.Pending).ToListAsync(cancellationToken);
            return [.. roles.OrderBy(r => r.RoleId, StringComparer.Ordinal).Select(role => new RoleDto(
                role.RoleId,
                role.DisplayName,
                [.. permissions.Where(p => p.RoleId == role.RoleId).Select(p => p.PermissionId).Order(StringComparer.Ordinal)],
                role.TemplateId,
                role.IsSystem,
                [.. proposals.Where(p => p.RoleId == role.RoleId).OrderBy(p => p.CreatedAt).Select(p => new RoleTemplateProposalDto(
                    p.Id.ToString("D"), p.TemplateId, p.DisplayName, JsonSerializer.Deserialize<string[]>(p.Permissions) ?? [], p.CreatedAt))]))];
        }, cancellationToken);
}
