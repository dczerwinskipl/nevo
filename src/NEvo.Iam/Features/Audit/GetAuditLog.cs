using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using NEvo.Audit.EntityFramework;
using NEvo.Authorization;
using NEvo.Core;
using NEvo.Iam.Features;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Queries;

namespace NEvo.Iam;

/// <summary>
/// The IAM audit log (<c>iam.audit.read</c>): records with <c>RecordedAt &gt;= From</c>, oldest first, at most
/// <paramref name="Take"/> (1–1000).
/// </summary>
[RequirePermission<ReadAudit>]
public sealed record GetAuditLog(DateTimeOffset? From, int Take) : Query<IReadOnlyList<AuditEntryDto>>;

/// <summary>One append-only audit record; <see cref="Details"/> are already redacted.</summary>
public sealed record AuditEntryDto(
    string Id,
    string OperationId,
    string? ParentOperationId,
    string Operation,
    string Action,
    string Outcome,
    string Source,
    SubjectRef? Actor,
    string? Target,
    string? ReasonCode,
    IReadOnlyDictionary<string, string>? Details,
    string? CorrelationId,
    DateTimeOffset RecordedAt);

internal sealed class GetAuditLogHandler(IamReadSide reads) : IQueryHandler<GetAuditLog, IReadOnlyList<AuditEntryDto>>
{
    private readonly IamReadSide _reads = Check.Null(reads);

    internal const int MaxTake = 1000;

    public async Task<Either<Exception, IReadOnlyList<AuditEntryDto>>> HandleAsync(GetAuditLog query, IMessageContext messageContext, CancellationToken cancellationToken)
    {
        Check.Null(query);
        if (query.Take is < 1 or > MaxTake)
            return new ValidationException($"Take must be between 1 and {MaxTake}.");

        return await _reads.ReadAsync<IReadOnlyList<AuditEntryDto>>(ReadAudit.Descriptor, async db =>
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
    private static async Task<List<AuditRecord>> PageAsync(IamDbContext db, GetAuditLog query, CancellationToken cancellationToken)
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
}
