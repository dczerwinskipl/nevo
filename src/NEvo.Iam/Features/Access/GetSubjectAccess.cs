using NEvo.Authorization;
using NEvo.Authorization.Extensibility;
using NEvo.Core;
using NEvo.Iam.Features;
using NEvo.Iam.Management;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Queries;

namespace NEvo.Iam;

/// <summary>A subject's assignments, direct grants and effective grants with provenance (<c>iam.access.read</c>).</summary>
[RequirePermission<ReadAccess>]
public sealed record GetSubjectAccess(SubjectRef Subject) : Query<SubjectAccessDto>;

public sealed record SubjectAccessDto(
    SubjectRef Subject,
    IReadOnlyList<AssignmentDto> Assignments,
    IReadOnlyList<DirectGrantDto> Grants,
    IReadOnlyList<EffectiveGrantDto> EffectiveGrants);

public sealed record AssignmentDto(
    string AssignmentId, string RoleId, ScopeDto Scope, IReadOnlyDictionary<string, ScopeDto> Restrictions, string? Provenance, DateTimeOffset CreatedAt);

/// <summary>A stored direct grant; <see cref="Provenance"/> is, for example, <c>bootstrap:&lt;nonce&gt;</c> or <c>management</c>.</summary>
public sealed record DirectGrantDto(string GrantId, string Permission, ScopeDto Scope, string? Provenance, DateTimeOffset CreatedAt);

/// <summary>
/// An effective grant after normalization. <see cref="Source"/> is <c>role-assignment</c> (with <see cref="RoleId"/>) or
/// <c>direct-grant</c>; <see cref="SourceId"/> is the assignment or grant id.
/// </summary>
public sealed record EffectiveGrantDto(string Permission, ScopeDto Scope, string Source, string? RoleId, string? SourceId);

internal sealed class GetSubjectAccessHandler(IamReadSide reads, IPermissionRegistry registry) : IQueryHandler<GetSubjectAccess, SubjectAccessDto>
{
    private readonly IamReadSide _reads = Check.Null(reads);
    private readonly IPermissionRegistry _registry = Check.Null(registry);

    public async Task<Either<Exception, SubjectAccessDto>> HandleAsync(GetSubjectAccess query, IMessageContext messageContext, CancellationToken cancellationToken)
    {
        var subject = Check.Null(query).Subject;
        if (IamValidation.Subject(subject) is { } invalid)
            return invalid;

        return await _reads.ReadAsync<SubjectAccessDto>(ReadAccess.Descriptor, async db =>
        {
            var access = await IamEffectiveAccess.ReadSubjectAsync(db, subject.Kind, subject.Id, cancellationToken);
            var stored = access.Stored;
            var effective = IamEffectiveAccess.Evaluate(access.Source, _registry).Grants;
            return new SubjectAccessDto(
                subject,
                [.. stored.Assignments.OrderBy(a => a.CreatedAt).ThenBy(a => a.AssignmentId).Select(a => new AssignmentDto(
                    a.AssignmentId.ToString("D"),
                    a.RoleId,
                    IamReadSide.ToDto(ScopeJson.Deserialize(a.Scope)),
                    ScopeJson.DeserializeRestrictions(a.Restrictions).ToDictionary(r => r.Key.Value, r => IamReadSide.ToDto(r.Value), StringComparer.Ordinal),
                    a.Provenance,
                    a.CreatedAt))],
                [.. stored.Grants.OrderBy(g => g.CreatedAt).ThenBy(g => g.GrantId).Select(g => new DirectGrantDto(
                    g.GrantId.ToString("D"), g.PermissionId, IamReadSide.ToDto(ScopeJson.Deserialize(g.Constraints)), g.Provenance, g.CreatedAt))],
                [.. effective.Select(g => new EffectiveGrantDto(
                    g.Permission.Value, IamReadSide.ToDto(g.Constraints), g.Provenance?.Source ?? "direct-grant", g.Provenance?.RoleId, g.Provenance?.AssignmentId))]);
        }, cancellationToken);
    }
}
