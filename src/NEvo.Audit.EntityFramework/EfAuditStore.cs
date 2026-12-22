using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NEvo.Audit.Extensibility;
using NEvo.Core;
using NEvo.Transactions;

namespace NEvo.Audit.EntityFramework;

/// <summary>Per-context audit state: the audit-only mode of the failure writer, and the capture of the save in flight.</summary>
internal sealed class AuditContextState
{
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<DbContext, AuditContextState> States = new();

    public static AuditContextState Of(DbContext context) => States.GetValue(context, _ => new AuditContextState());

    public bool AuditOnly { get; set; }

    public PendingSave? Pending { get; set; }
}

/// <summary>
/// The EF store adapter (scoped): success records are added to the scope's <typeparamref name="TContext"/>; failure records are
/// written in the scope's own audit-only transaction. The failure writer resolves it from a fresh DI scope.
/// </summary>
internal sealed class EfAuditStore<TContext>(
    EfAuditLog log, IServiceProvider services, TimeProvider timeProvider) : IAuditStore where TContext : DbContext
{
    private readonly EfAuditLog _log = Check.Null(log);
    private readonly IServiceProvider _services = Check.Null(services);
    private readonly TimeProvider _time = Check.Null(timeProvider);

    public string StoreKey => _log.StoreKey;

    public bool RequireRecords => _log.RequireRecords;

    public void Append(AuditOperationInfo operation, AuditEvent auditEvent, AuditMetadata metadata)
    {
        var context = _services.GetRequiredService<TContext>();
        if (AuditContextState.Of(context).AuditOnly)
        {
            throw new AuditConfigurationException("Success audit records cannot be written in an audit-only transaction.");
        }

        var actor = auditEvent.Actor ?? metadata.Actor;
        context.Add(AuditRecord.Create(
            operation,
            auditEvent.Action,
            auditEvent.Outcome,
            AuditRecordSource.Operation,
            auditEvent.Target,
            auditEvent.ReasonCode,
            actor is null ? null : actor.ToKey()[..actor.ToKey().IndexOf(':')],
            actor?.Id,
            auditEvent.Details,
            metadata,
            _time.GetUtcNow()));
    }

    public async Task<Either<Exception, Unit>> WriteFailureAsync(AuditFailure failure, CancellationToken cancellationToken)
    {
        // RequiresNew: a fresh audit-only transaction even inside a running flow; never retried.
        var policy = new TransactionPolicy(TransactionPropagation.RequiresNew, StoreKey: _log.StoreKey, RetryMode: TransactionRetryMode.Disabled);
        return await _services.GetRequiredService<ITransactionalExecutor>().ExecuteAsync<IServiceProvider, Unit>(
            policy,
            async (scope, token) =>
            {
                var context = scope.GetRequiredService<TContext>();
                AuditContextState.Of(context).AuditOnly = true;
                if (failure.Outcome == AuditOutcome.OutcomeUnknown
                    && await context.Set<AuditRecord>().AsNoTracking()
                        .AnyAsync(r => r.OperationId == failure.OperationId && r.Source == AuditRecordSource.Operation, token))
                {
                    // The commit happened: an Operation-source record of this operation exists.
                    return Unit.Default;
                }

                var actor = failure.Metadata.Actor;
                context.Add(AuditRecord.Create(
                    new AuditOperationInfo(failure.OperationId, failure.ParentOperationId, failure.Operation, _log.StoreKey),
                    $"operation.{failure.Outcome.ToString().ToLowerInvariant()}",
                    failure.Outcome,
                    AuditRecordSource.FinalOutcome,
                    failure.Target,
                    failure.ReasonCode,
                    actor is null ? null : actor.ToKey()[..actor.ToKey().IndexOf(':')],
                    actor?.Id,
                    failure.Details,
                    failure.Metadata,
                    failure.CompletedAt));
                await context.SaveChangesAsync(token);
                return Either<Exception, Unit>.Right(Unit.Default);
            },
            cancellationToken);
    }
}
