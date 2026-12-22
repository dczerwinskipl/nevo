using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using NEvo.Audit.EntityFramework;
using NEvo.Authorization;
using NEvo.Authorization.Extensibility;
using NEvo.Core;

namespace NEvo.Iam.Management;

/// <summary>
/// The IAM read side: every query checks its permission with the local provider and reads through its own read-only, non-tracking
/// <see cref="IamDbContext"/> from <see cref="IDbContextFactory{TContext}"/> (never enlisted, never written).
/// </summary>
internal sealed class IamQueryService(IDbContextFactory<IamDbContext> contexts, IAuthorizer authorizer, IPermissionRegistry registry)
{
    internal const int MaxAuditTake = 1000;

    private readonly IDbContextFactory<IamDbContext> _contexts = Check.Null(contexts);
    private readonly IAuthorizer _authorizer = Check.Null(authorizer);
    private readonly IPermissionRegistry _registry = Check.Null(registry);

    public Task<Either<Exception, CatalogDto>> GetCatalogAsync(CancellationToken cancellationToken)
        => ReadAsync<CatalogDto>(ReadCatalog.Descriptor, async db =>
        {
            var rows = await db.Set<CatalogPermission>().AsNoTracking().ToListAsync(cancellationToken);
            return new CatalogDto([.. rows
                .OrderBy(r => r.Source, StringComparer.Ordinal).ThenBy(r => r.PermissionId, StringComparer.Ordinal)
                .Select(r => new CatalogPermissionDto(r.Source, r.PermissionId, r.DisplayName, r.Group, DimensionIds(r.Dimensions), r.DescriptorHash, r.Status.ToString()))]);
        }, cancellationToken);

    public Task<Either<Exception, IReadOnlyList<RoleDto>>> GetRolesAsync(CancellationToken cancellationToken)
        => ReadAsync<IReadOnlyList<RoleDto>>(ReadRoles.Descriptor, async db =>
        {
            var roles = await db.Set<RoleEntity>().AsNoTracking().ToListAsync(cancellationToken);
            var permissions = await db.Set<RolePermission>().AsNoTracking().ToListAsync(cancellationToken);
            var proposals = await db.Set<RoleTemplateProposal>().AsNoTracking().Where(p => p.Status == ProposalStatus.Pending).ToListAsync(cancellationToken);
            return [.. roles.OrderBy(r => r.RoleId, StringComparer.Ordinal).Select(role => new RoleDto(
                role.RoleId,
                role.DisplayName,
                [.. permissions.Where(p => p.RoleId == role.RoleId).Select(p => p.PermissionId).Order(StringComparer.Ordinal)],
                role.TemplateId,
                role.IsSystem,
                [.. proposals.Where(p => p.RoleId == role.RoleId).OrderBy(p => p.CreatedAt).Select(p => new RoleTemplateProposalDto(
                    p.Id.ToString("D"), p.TemplateId, p.DisplayName, JsonSerializer.Deserialize<string[]>(p.Permissions) ?? [], p.CreatedAt))]))];
        }, cancellationToken);

    public async Task<Either<Exception, SubjectAccessDto>> GetSubjectAccessAsync(SubjectRef subject, CancellationToken cancellationToken)
    {
        if (Validation.Subject(subject) is { } invalid)
            return invalid;

        return await ReadAsync<SubjectAccessDto>(ReadAccess.Descriptor, async db =>
        {
            var stored = await IamAccessReader.LoadAsync(db, subject.Kind, subject.Id, cancellationToken);
            var effective = GrantNormalizer.Normalize(stored.ToSource(), _registry).Grants;
            return new SubjectAccessDto(
                subject,
                [.. stored.Assignments.OrderBy(a => a.CreatedAt).ThenBy(a => a.AssignmentId).Select(a => new AssignmentDto(
                    a.AssignmentId.ToString("D"),
                    a.RoleId,
                    ToDto(ScopeJson.Deserialize(a.Scope)),
                    ScopeJson.DeserializeRestrictions(a.Restrictions).ToDictionary(r => r.Key.Value, r => ToDto(r.Value), StringComparer.Ordinal),
                    a.Provenance,
                    a.CreatedAt))],
                [.. stored.Grants.OrderBy(g => g.CreatedAt).ThenBy(g => g.GrantId).Select(g => new DirectGrantDto(
                    g.GrantId.ToString("D"), g.PermissionId, ToDto(ScopeJson.Deserialize(g.Constraints)), g.Provenance, g.CreatedAt))],
                [.. effective.Select(g => new EffectiveGrantDto(
                    g.Permission.Value, ToDto(g.Constraints), g.Provenance?.Source ?? "direct-grant", g.Provenance?.RoleId, g.Provenance?.AssignmentId))]);
        }, cancellationToken);
    }

    public async Task<Either<Exception, IReadOnlyList<AuditEntryDto>>> GetAuditLogAsync(GetAuditLog query, CancellationToken cancellationToken)
    {
        Check.Null(query);
        if (query.Take is < 1 or > MaxAuditTake)
            return new ValidationException($"Take must be between 1 and {MaxAuditTake}.");

        return await ReadAsync<IReadOnlyList<AuditEntryDto>>(ReadAudit.Descriptor, async db =>
        {
            var page = await PageAsync(db, query, cancellationToken);
            return [.. page.Select(r => new AuditEntryDto(
                r.Id.ToString("D"),
                r.OperationId.ToString("D"),
                r.ParentOperationId?.ToString("D"),
                r.Operation,
                r.Action,
                r.Outcome.ToString(),
                r.Source.ToString(),
                r.ActorKind is { } kind && r.ActorId is { } id ? new SubjectRef(kind, id) : null,
                r.Target,
                r.ReasonCode,
                r.Details is { Length: > 0 } details ? JsonSerializer.Deserialize<Dictionary<string, string>>(details) : null,
                r.CorrelationId,
                r.RecordedAt))];
        }, cancellationToken);
    }

    /// <summary>
    /// Filters and orders in the database. SQLite cannot compare or order <see cref="DateTimeOffset"/> columns, so on SQLite the
    /// page is selected in memory (development and test databases).
    /// </summary>
    private static async Task<List<NEvo.Audit.EntityFramework.AuditRecord>> PageAsync(IamDbContext db, GetAuditLog query, CancellationToken cancellationToken)
    {
        var records = db.AuditRecords();
        if (db.Database.ProviderName?.EndsWith(".Sqlite", StringComparison.Ordinal) == true)
        {
            return [.. (await records.ToListAsync(cancellationToken))
                .Where(r => query.From is not { } from || r.RecordedAt >= from)
                .OrderBy(r => r.RecordedAt).ThenBy(r => r.Id)
                .Take(query.Take)];
        }

        if (query.From is { } since)
            records = records.Where(r => r.RecordedAt >= since);
        return await records.OrderBy(r => r.RecordedAt).ThenBy(r => r.Id).Take(query.Take).ToListAsync(cancellationToken);
    }

    private async Task<Either<Exception, T>> ReadAsync<T>(PermissionDescriptor permission, Func<IamDbContext, Task<T>> read, CancellationToken cancellationToken)
    {
        var granted = await _authorizer.For(permission).EnsureGrantedAsync(cancellationToken);
        if (granted.Failed(out var denied, out _))
            return denied;

        try
        {
            await using var db = await _contexts.CreateDbContextAsync(cancellationToken);
            db.ChangeTracker.QueryTrackingBehavior = QueryTrackingBehavior.NoTracking;
            return await read(db);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            return exception;
        }
    }

    internal static ScopeDto ToDto(IReadOnlyDictionary<string, ScopeConstraint> constraints)
        => new(constraints.ToDictionary(
            c => c.Key,
            c => c.Value is ScopeConstraint.Values values
                ? new ScopeValueDto([.. values.Items.Order(StringComparer.Ordinal)], false)
                : ScopeValueDto.All,
            StringComparer.Ordinal));

    private static IReadOnlyList<string> DimensionIds(string json)
        => [.. (JsonSerializer.Deserialize<JsonElement[]>(json) ?? [])
            .Select(d => d.TryGetProperty("id", out var id) ? id.GetString() : null)
            .OfType<string>()];
}
