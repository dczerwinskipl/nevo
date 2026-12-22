using System.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NEvo.Audit.Extensibility;
using NEvo.Authorization;
using NEvo.Authorization.Extensibility;
using NEvo.Core;
using NEvo.Transactions;
using NEvo.Transactions.Extensibility;

namespace NEvo.Audit.Internal;

/// <summary>The logs of the application, by normalized store key (adapters register one per store).</summary>
internal sealed class AuditStores
{
    private readonly Dictionary<string, AuditStoreRegistration> _stores = [];

    public static string Normalize(string? storeKey) => storeKey ?? string.Empty;

    public void Add(AuditStoreRegistration registration)
    {
        var key = Normalize(registration.StoreKey);
        lock (_stores)
        {
            if (!_stores.TryAdd(key, registration with { StoreKey = key }))
            {
                throw new AuditConfigurationException($"Store '{key}' already has an audit log; two logs cannot share a store.");
            }
        }
    }

    public AuditStoreRegistration? Find(string? storeKey)
    {
        lock (_stores)
        {
            return _stores.GetValueOrDefault(Normalize(storeKey));
        }
    }

    public IReadOnlyCollection<AuditStoreRegistration> All
    {
        get
        {
            lock (_stores)
            {
                return [.. _stores.Values];
            }
        }
    }
}

/// <summary>
/// Shared audit mechanics: store selection, entry allocation, execution scopes (flush at push and pop, the transaction-before-work
/// check, completeness) and the owner's final classification and failure audit.
/// </summary>
internal sealed class AuditRuntime(
    TimeProvider timeProvider,
    IOptions<AuditOptions> options,
    TransactionalOptions transactionalOptions,
    AuditStores stores,
    AuditFailureWriter failureWriter,
    ILoggerFactory? loggerFactory = null)
{
    private readonly TimeProvider _time = Check.Null(timeProvider);
    private readonly IOptions<AuditOptions> _options = Check.Null(options);
    private readonly TransactionalOptions _transactional = Check.Null(transactionalOptions);
    private readonly AuditFailureWriter _failureWriter = Check.Null(failureWriter);
    private readonly ILogger _logger = (ILogger?)loggerFactory?.CreateLogger<AuditRuntime>() ?? NullLogger.Instance;

    public AuditStores Stores { get; } = Check.Null(stores);

    public DateTimeOffset Now => _time.GetUtcNow();

    /// <summary>The effective store of a policy: its explicit key, otherwise the transactional default, otherwise the default store.</summary>
    public string EffectiveStoreKey(string? policyStoreKey) => AuditStores.Normalize(policyStoreKey ?? _transactional.DefaultStoreKey);

    /// <summary>
    /// Allocates a logical entry with captured metadata. The parent is the innermost open entry of the flow; the caller attaches
    /// the entry to its execution scope (<see cref="ExecutionScopeEntries{T}.Attach"/>).
    /// </summary>
    public AuditOperationEntry Allocate(string operation, string storeKey, IExecutionScopeAccessor accessor, IServiceProvider services)
    {
        var builder = new AuditMetadataBuilder();
        try
        {
            foreach (var enricher in services.GetServices<IAuditMetadataEnricher>())
            {
                enricher.Enrich(builder);
            }
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "An audit metadata enricher failed for operation {Operation}.", operation);
        }

        var metadata = new AuditMetadata(
            CaptureActor(services),
            builder.MessageId,
            builder.CorrelationId ?? Activity.Current?.TraceId.ToString(),
            builder.CausationId,
            _options.Value.ApplicationContext,
            _time.GetUtcNow());
        return new AuditOperationEntry(
            operation, storeKey, ExecutionScopeEntries<AuditOperationEntry>.Innermost(accessor)?.OperationId, metadata);
    }

    /// <summary>
    /// Runs <paramref name="body"/> as the execution scope of <paramref name="entry"/>: checks that a transaction on the log's
    /// store is active (the body is not entered otherwise), flushes pending tracked changes under the parent scope, opens the
    /// scope, flushes again under the ending scope and decides completeness.
    /// </summary>
    public async Task<Either<Exception, T>> ExecuteScopeAsync<T>(
        AuditOperationEntry entry, IServiceProvider services, Func<Task<Either<Exception, T>>> body, CancellationToken cancellationToken)
    {
        ITransactionBoundary transaction;
        AuditStoreRegistration registration;
        try
        {
            registration = Stores.Find(entry.StoreKey)
                ?? throw new AuditConfigurationException($"Store '{DisplayKey(entry.StoreKey)}' has no audit log; the audited operation '{entry.Operation}' cannot run.");
            transaction = services.GetService<ITransactionContext>()?.CurrentTransaction
                ?? throw new AuditConfigurationException(
                    $"Audited operation '{entry.Operation}' needs an active transaction on store '{DisplayKey(entry.StoreKey)}' before it runs.");
            if (!string.Equals(AuditStores.Normalize(transaction.StoreKey), entry.StoreKey, StringComparison.Ordinal))
            {
                throw new TransactionGuaranteeException(
                    $"Audited operation '{entry.Operation}' writes to store '{DisplayKey(entry.StoreKey)}' but the active transaction is on store '{DisplayKey(transaction.StoreKey)}'.");
            }

            var flushed = await transaction.CheckpointAsync(cancellationToken);
            if (flushed.LeftOrNull() is { } flushError)
            {
                return flushError;
            }
        }
        catch (Exception exception)
        {
            return exception;
        }

        entry.MarkInvoked(transaction, services);
        entry.Open();
        try
        {
            var result = await body();
            if (result.IsLeft)
            {
                return result;
            }

            // Flush under this scope. A second flush writes the records the first one produced (automatic change events are
            // added while the save that caused them completes), so a failure to write them is attributed to this operation.
            var store = services.GetServices<IAuditStore>()
                .FirstOrDefault(s => string.Equals(AuditStores.Normalize(s.StoreKey), entry.StoreKey, StringComparison.Ordinal));
            for (var flush = 0; flush < 2; flush++)
            {
                store?.AttachPendingRecords();
                var flushed = await transaction.CheckpointAsync(cancellationToken);
                if (flushed.LeftOrNull() is { } error)
                {
                    return error;
                }
            }

            // Fail closed: a record that is still not persisted would let the change commit without it.
            if (store is { PendingRecords: > 0 })
            {
                return new AuditRecordMissingException(entry.Operation);
            }

            if (registration.RequireRecords && entry.AttributedChanges > 0 && entry.OwnRecords == 0)
            {
                return new AuditRecordMissingException(entry.Operation);
            }

            return result;
        }
        catch (Exception exception)
        {
            return exception;
        }
        finally
        {
            entry.Close();
        }
    }

    /// <summary>
    /// Once per root, after the whole operation completed: classifies each kept entry and writes one failure record per failed
    /// entry. <paramref name="transactionError"/> gives the completion error of the transaction an entry ran in (rule 5).
    /// Classification and writer errors never change the caller's result.
    /// </summary>
    public async Task FinishAsync(IEnumerable<AuditOperationEntry> entries, Func<AuditOperationEntry, Exception?> transactionError)
    {
        foreach (var entry in entries)
        {
            (AuditOutcome Outcome, string Reason)? classification;
            Exception? completionError;
            try
            {
                completionError = transactionError(entry);
                classification = AuditOutcomeClassifier.Classify(entry, completionError);
            }
            catch (Exception exception)
            {
                _logger.LogError(exception, "Audited operation {Operation} ({OperationId}) could not be classified.", entry.Operation, entry.OperationId);
                continue;
            }

            if (classification is not { } failure)
            {
                if (completionError is not null && AuditOutcomeClassifier.IsCancellationOnly(completionError))
                {
                    _logger.LogDebug("Audited operation {Operation} ({OperationId}) was cancelled before commit.", entry.Operation, entry.OperationId);
                }

                continue;
            }

            if (Stores.Find(entry.StoreKey) is null)
            {
                continue;
            }

            await _failureWriter.RecordAsync(entry.StoreKey, AuditOutcomeClassifier.ToFailure(entry, failure.Outcome, failure.Reason, Now));
        }
    }

    /// <summary>An entry that never reached an execution scope (the executor refused the work): classified on its own.</summary>
    public Task RecordUnattachedAsync(AuditOperationEntry entry, Exception? error) => FinishAsync([entry], _ => error);

    internal static string DisplayKey(string? storeKey) => string.IsNullOrEmpty(storeKey) ? "(default)" : storeKey;

    private static Principal? CaptureActor(IServiceProvider services)
    {
        try
        {
            var identity = services.GetService<IAuthorizationExecutionStateProvider>()?.Current.Identity;
            return identity is { } some ? some.MatchUnsafe(i => i.Actor, () => (Principal?)null) : null;
        }
        catch (Exception)
        {
            return null;
        }
    }
}
