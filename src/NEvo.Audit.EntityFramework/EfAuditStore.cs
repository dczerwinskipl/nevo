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

    /// <summary>Operation records appended and not yet persisted; kept outside the change tracker, which the application may clear.</summary>
    public List<AuditRecord> UnpersistedRecords { get; } = [];

    /// <summary>Forgets the records the save that just completed wrote.</summary>
    public void SettleRecords(DbContext context)
        => UnpersistedRecords.RemoveAll(r => context.Entry(r).State == EntityState.Unchanged);

    /// <summary>Re-adds records that are no longer tracked (the tracker was cleared before they were saved).</summary>
    public void ReattachRecords(DbContext context)
    {
        foreach (var record in UnpersistedRecords)
        {
            if (context.Entry(record).State == EntityState.Detached)
            {
                context.Add(record);
            }
        }
    }

    public PendingSave? Pending { get; set; }

    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<object, object> _storeOriginals = new();
    private int _subscribed;

    /// <summary>
    /// True when the original values of <paramref name="entity"/> are the store's: it was tracked by a query of this context, or
    /// it was added and saved here. Attached, updated or detached-then-reattached entities carry client-supplied originals.
    /// </summary>
    public bool HasStoreOriginals(object entity) => _storeOriginals.TryGetValue(entity, out _);

    /// <summary>Starts following the provenance of tracked entities; idempotent, and must run before the first query or save.</summary>
    public void Follow(DbContext context)
    {
        if (Interlocked.Exchange(ref _subscribed, 1) == 1)
        {
            return;
        }

        // Every start of tracking decides trust: a query grants it, any other way (Add, Attach, Update, Remove of a detached
        // instance, re-attaching after ChangeTracker.Clear, which raises no StateChanged) withdraws a stale grant.
        context.ChangeTracker.Tracked += (_, e) =>
        {
            if (e.FromQuery)
            {
                _storeOriginals.AddOrUpdate(e.Entry.Entity, e.Entry.Entity);
            }
            else
            {
                _storeOriginals.Remove(e.Entry.Entity);
            }
        };
        context.ChangeTracker.StateChanged += (_, e) =>
        {
            if (e.NewState == EntityState.Detached)
            {
                _storeOriginals.Remove(e.Entry.Entity);
            }
        };
    }

    /// <summary>Entities that were <c>Added</c> when the save in flight started; they gain store originals only once it succeeded.</summary>
    public List<object>? AddedInSave { get; set; }

    /// <summary>After a successful save: the added entities now hold exactly what was written, so their originals are the store's.</summary>
    public void TrustSavedAdds(DbContext context)
    {
        var added = AddedInSave;
        AddedInSave = null;
        if (added is null)
        {
            return;
        }

        foreach (var entity in added)
        {
            if (context.Entry(entity).State == EntityState.Unchanged)
            {
                _storeOriginals.AddOrUpdate(entity, entity);
            }
        }
    }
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
        var record = AuditRecord.Create(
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
            _time.GetUtcNow());
        context.Add(record);
        AuditContextState.Of(context).UnpersistedRecords.Add(record);
    }

    public void AttachPendingRecords()
    {
        var context = _services.GetRequiredService<TContext>();
        AuditContextState.Of(context).ReattachRecords(context);
    }

    public int PendingRecords
    {
        get
        {
            var context = _services.GetRequiredService<TContext>();
            var state = AuditContextState.Of(context);
            state.SettleRecords(context);
            return state.UnpersistedRecords.Count;
        }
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
