using System.Data.Common;
using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NEvo.Audit.Extensibility;
using NEvo.EntityFramework.Transactions;
using NEvo.Transactions.Extensibility;

namespace NEvo.Audit.EntityFramework;

/// <summary>
/// The single admission point of a tracked context (audit.md §4.2): every <c>SaveChanges</c> and every command gets one decision,
/// made in order by the rows below; the first match decides. It also attributes changes to the innermost open operation, writes
/// the automatic change events and enforces append-only audit rows.
/// </summary>
internal sealed class EfAuditInterceptor : DbCommandInterceptor, ISaveChangesInterceptor, IQueryExpressionInterceptor, IMaterializationInterceptor
{
    private readonly EfAuditLog _log;
    private readonly IServiceProvider _services;
    private readonly ILogger _logger;

    public EfAuditInterceptor(EfAuditLog log, IServiceProvider services)
    {
        _log = log;
        _services = services;
        _logger = (ILogger?)services.GetService<ILoggerFactory>()?.CreateLogger<EfAuditInterceptor>() ?? NullLogger.Instance;
    }

    // ---- (0) provenance of tracked originals -----------------------------------------------------------------------------------

    /// <summary>Runs before the first entity of a query is tracked, so the context's tracking events are followed from then on.</summary>
    public object InitializedInstance(MaterializationInterceptionData materializationData, object instance)
    {
        if (materializationData.Context is { } context)
        {
            AuditContextState.Of(context).Follow(context);
        }

        return instance;
    }

    // ---- (a) SaveChanges ---------------------------------------------------------------------------------------------------

    public InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        Inspect(eventData.Context);
        return result;
    }

    public ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        Inspect(eventData.Context);
        return ValueTask.FromResult(result);
    }

    public int SavedChanges(SaveChangesCompletedEventData eventData, int result)
    {
        Apply(eventData.Context);
        return result;
    }

    public ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default)
    {
        Apply(eventData.Context);
        return ValueTask.FromResult(result);
    }

    public void SaveChangesFailed(DbContextErrorEventData eventData) => Fail(eventData.Context);

    public Task SaveChangesFailedAsync(DbContextErrorEventData eventData, CancellationToken cancellationToken = default)
    {
        Fail(eventData.Context);
        return Task.CompletedTask;
    }

    public void SaveChangesCanceled(DbContextEventData eventData) => Clear(eventData.Context);

    public Task SaveChangesCanceledAsync(DbContextEventData eventData, CancellationToken cancellationToken = default)
    {
        Clear(eventData.Context);
        return Task.CompletedTask;
    }

    private void Inspect(DbContext? context)
    {
        if (context is null)
        {
            return;
        }

        var state = AuditContextState.Of(context);
        state.Follow(context);
        state.Pending = null;
        var pending = context.ChangeTracker.Entries()
            .Where(e => e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted)
            .ToList();
        state.AddedInSave = pending.Where(e => e.State == EntityState.Added).Select(e => e.Entity).ToList();
        if (pending.Count == 0)
        {
            return;
        }

        // Row 1: append-only (unconditional).
        foreach (var entry in pending)
        {
            if (entry.Entity is AuditRecord record && (entry.State != EntityState.Added || !AuditRecord.IsGenuine(record)))
            {
                throw new AuditConfigurationException(
                    entry.State == EntityState.Added
                        ? "Audit records are created only by NEvo.Audit; a forged audit record was rejected."
                        : $"Audit records are append-only; a {entry.State} audit record was rejected.");
            }
        }

        // Row 2: audit-only mode (the failure writer's own transaction): nothing but added FinalOutcome records.
        if (state.AuditOnly)
        {
            foreach (var entry in pending)
            {
                if (entry is not { State: EntityState.Added, Entity: AuditRecord { Source: AuditRecordSource.FinalOutcome } })
                {
                    throw new AuditConfigurationException(
                        $"Audit-only transactions accept only added failure audit records; '{entry.Metadata.DisplayName()}' ({entry.State}) was rejected.");
                }
            }

            state.Pending = new PendingSave { IncludesRecords = true };
            return;
        }

        var records = pending.Count(e => e.Entity is AuditRecord);

        // Row 4: an open audited operation of this store with an active coordinator transaction.
        if (InOperation(context))
        {
            var counted = pending.Where(e => e.Entity is not AuditRecord && !_log.IsIgnored(e.Entity)).ToList();
            var save = new PendingSave { AttributedChanges = counted.Count, IncludesRecords = records > 0, InOperation = true };
            foreach (var entry in pending.Where(e => e.Entity is not AuditRecord))
            {
                if (_log.Recorded.FirstOrDefault(r => r.Matches(entry.Entity)) is { } recorded)
                {
                    save.Captures.Add(ChangeCapture.Capture(entry, recorded, _logger));
                }
            }

            state.Pending = save;
            return;
        }

        state.Pending = new PendingSave { IncludesRecords = records > 0 };
        var others = pending.Where(e => e.Entity is not AuditRecord).ToList();

        // Row 5: a recorded type outside an audited operation.
        if (others.Any(e => _log.IsRecorded(e.Entity)))
        {
            state.Pending = null;
            throw new AuditOperationRequiredException(
                "A change of an entity whose changes are recorded needs an audited operation (a command, [Audited] or IAuditedExecutor.ExecuteAsync).");
        }

        // Row 6: the log does not require audited operations.
        if (!_log.RequireAuditedOperation)
        {
            return;
        }

        // Audit rows are written only by an audited operation or the audit-only failure transaction (rows 2 and 4): a save carrying
        // them anywhere else is never admitted, and no exemption sees or lifts it.
        if (records > 0)
        {
            state.Pending = null;
            throw new AuditOperationRequiredException(
                $"Audit records are written only inside an audited operation of store '{AuditRuntimeKey(_log.StoreKey)}'; the save was rejected before SQL.");
        }

        // Row 7: an exemption admits the whole save.
        var request = new AuditSaveRequest(_log.StoreKey, context, others);
        if (others.Count == 0 || _log.Exemptions.Any(type => ((IAuditWriteExemption)ServicesOf(context).GetRequiredService(type)).AllowsSave(request)))
        {
            return;
        }

        // Row 8.
        state.Pending = null;
        throw new AuditOperationRequiredException(
            $"Changes to store '{AuditRuntimeKey(_log.StoreKey)}' need an audited operation (RequireAuditedOperation); the save was rejected before SQL.");
    }

    private void Apply(DbContext? context)
    {
        if (context is null)
        {
            return;
        }

        var state = AuditContextState.Of(context);
        state.TrustSavedAdds(context);
        state.SettleRecords(context);
        var save = state.Pending;
        state.Pending = null;
        if (save is not { InOperation: true })
        {
            return;
        }

        if (save.AttributedChanges > 0)
        {
            SinkOf(context).Attribute(_log.StoreKey, save.AttributedChanges);
        }

        foreach (var captured in save.Captures)
        {
            var key = captured.Key ?? ChangeCapture.KeyOf(captured.Entry);
            var details = new Dictionary<string, string> { ["changed"] = string.Join(",", captured.Changed) };
            if (captured.Values is not null)
            {
                foreach (var (name, value) in captured.Values)
                {
                    details[name] = value;
                }
            }

            SinkOf(context).Record(
                _log.StoreKey,
                new AuditEvent($"{captured.EntityType}.{captured.State.ToString().ToLowerInvariant()}", key, details));
        }
    }

    private void Fail(DbContext? context)
    {
        if (context is null)
        {
            return;
        }

        var state = AuditContextState.Of(context);
        var save = state.Pending;
        state.Pending = null;
        state.AddedInSave = null;
        if (save is { IncludesRecords: true })
        {
            SinkOf(context).MarkRecordWriteFailed(_log.StoreKey);
        }
    }

    private static void Clear(DbContext? context)
    {
        if (context is not null)
        {
            var state = AuditContextState.Of(context);
            state.Pending = null;
            state.AddedInSave = null;
        }
    }

    // ---- (b) query compilation -------------------------------------------------------------------------------------------

    public Expression QueryCompilationStarting(Expression queryExpression, QueryExpressionEventData eventData)
    {
        if (BulkRootsAtAuditRecords(queryExpression))
        {
            throw new AuditConfigurationException(
                "Audit records are append-only; ExecuteUpdate/ExecuteDelete on the audit table is rejected.");
        }

        return queryExpression;
    }

    private static bool BulkRootsAtAuditRecords(Expression expression)
    {
        if (expression is not MethodCallExpression { Method.Name: "ExecuteUpdate" or "ExecuteDelete" } bulk
            || bulk.Method.DeclaringType != typeof(EntityFrameworkQueryableExtensions))
        {
            return false;
        }

        var source = bulk.Arguments[0];
        while (true)
        {
            switch (source)
            {
                case MethodCallExpression call when call.Arguments.Count > 0:
                    source = call.Arguments[0];
                    continue;
                case ConstantExpression { Value: IQueryable queryable }:
                    return queryable.ElementType == typeof(AuditRecord);
                case ConstantExpression { Value: null }:
                    return false;
                case { } other:
                    return other.Type.IsGenericType && other.Type.GetGenericArguments().Contains(typeof(AuditRecord));
            }
        }
    }

    // ---- (c) commands (every execution, including query-cache hits) -----------------------------------------------------

    public override InterceptionResult<DbDataReader> ReaderExecuting(
        DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
    {
        Admit(command, eventData);
        return result;
    }

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        Admit(command, eventData);
        return ValueTask.FromResult(result);
    }

    public override InterceptionResult<int> NonQueryExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<int> result)
    {
        Admit(command, eventData);
        return result;
    }

    public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        Admit(command, eventData);
        return ValueTask.FromResult(result);
    }

    public override InterceptionResult<object> ScalarExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<object> result)
    {
        Admit(command, eventData);
        return result;
    }

    public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<object> result, CancellationToken cancellationToken = default)
    {
        Admit(command, eventData);
        return ValueTask.FromResult(result);
    }

    private void Admit(DbCommand command, CommandEventData eventData)
    {
        var context = eventData.Context;
        var source = eventData.CommandSource;

        // Row 0: reads and schema commands. SaveChanges: already admitted in (a).
        if (context is null || source is CommandSource.LinqQuery or CommandSource.Migrations or CommandSource.Scaffolding
                or CommandSource.ValueGenerator or CommandSource.SaveChanges)
        {
            return;
        }

        var isRaw = source is CommandSource.ExecuteSqlRaw or CommandSource.FromSqlQuery or CommandSource.Unknown;

        // Row 2: audit-only mode accepts no bulk or raw command.
        if (AuditContextState.Of(context).AuditOnly)
        {
            throw new AuditConfigurationException("Audit-only transactions accept only added failure audit records; a bulk or raw command was rejected.");
        }

        // Row 3: raw SQL when the log rejects it.
        if (isRaw && _log.RejectRawSql)
        {
            throw new AuditConfigurationException("Raw SQL is rejected on this audit log (RejectRawSql).");
        }

        // Row 4: inside an audited operation: allowed and attributed as one change.
        if (InOperation(context))
        {
            SinkOf(context).Attribute(_log.StoreKey, 1);
            return;
        }

        // Row 5: on a log with recorded types, any bulk or raw command outside an operation fails closed.
        if (_log.Recorded.Count > 0)
        {
            throw new AuditOperationRequiredException(
                "Bulk and raw commands on a log that records changes need an audited operation; the command was rejected before SQL.");
        }

        // Row 6.
        if (!_log.RequireAuditedOperation)
        {
            return;
        }

        // Row 7: the exemption is consulted per execution, last (it may consume a one-shot permit).
        var request = new AuditCommandRequest(_log.StoreKey, context, command, source);
        if (_log.Exemptions.Any(type => ((IAuditWriteExemption)ServicesOf(context).GetRequiredService(type)).AllowsCommand(request)))
        {
            return;
        }

        // Row 8.
        throw new AuditOperationRequiredException(
            $"Commands on store '{AuditRuntimeKey(_log.StoreKey)}' need an audited operation (RequireAuditedOperation); the command was rejected before SQL.");
    }

    // ---- helpers ------------------------------------------------------------------------------------------------------------

    private IAuditChangeSink SinkOf(DbContext context) => ServicesOf(context).GetRequiredService<IAuditChangeSink>();

    private bool InOperation(DbContext context)
    {
        if (!SinkOf(context).Innermost(_log.StoreKey).IsSome)
        {
            return false;
        }

        var transaction = EfCommitOwnershipInterceptor.CoordinatorOf(context)?.CurrentTransaction;
        return transaction is { State: EfTransactionCompletionState.Active }
               && string.Equals(transaction.StoreKey ?? string.Empty, _log.StoreKey, StringComparison.Ordinal)
               && ReferenceEquals(context.Database.CurrentTransaction?.GetDbTransaction(), transaction.DbTransaction);
    }

    /// <summary>The application provider the context was created in (its DI scope), otherwise the one captured at registration.</summary>
    private IServiceProvider ServicesOf(DbContext context)
        => context.GetService<IDbContextOptions>().FindExtension<CoreOptionsExtension>()?.ApplicationServiceProvider ?? _services;

    private static string AuditRuntimeKey(string key) => string.IsNullOrEmpty(key) ? "(default)" : key;
}
