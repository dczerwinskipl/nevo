using LanguageExt;
using NEvo.Audit;
using NEvo.Audit.EntityFramework;
using NEvo.Authorization;
using NEvo.Authorization.EntityFramework;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Queries;
using Shop.Configuration.Authorization;
using Shop.Configuration.Persistence;

namespace Shop.Configuration.UseCases;

// Reading the audit trail through the authorization API.
public sealed record AuditLine(DateTimeOffset At, string Operation, string Action, AuditOutcome Outcome, string? ActorId, string? Details);

[RequirePermission<ReadConfigurationAudit>]
public sealed record GetSettingHistory(string Key, int Take) : Query<IReadOnlyList<AuditLine>>;

public sealed class GetSettingHistoryHandler(IAuthorizer authorizer, ConfigDbContext db) : IQueryHandler<GetSettingHistory, IReadOnlyList<AuditLine>>
{
    public Task<Either<Exception, IReadOnlyList<AuditLine>>> HandleAsync(GetSettingHistory query, IMessageContext context, CancellationToken ct) =>
        authorizer.For<ReadConfigurationAudit>().Query(db.AuditRecords())
            .Where(r => r.Target == query.Key)
            .OrderByDescending(r => r.RecordedAt)
            .Take(query.Take)
            .Select(r => new AuditLine(r.RecordedAt, r.Operation, r.Action, r.Outcome, r.ActorId, r.Details))
            .ToListAsync(ct);
}
