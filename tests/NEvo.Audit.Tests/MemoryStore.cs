using System.Data;
using Microsoft.Extensions.DependencyInjection;
using NEvo.Audit.Extensibility;
using NEvo.Transactions;
using NEvo.Transactions.Extensibility;

namespace NEvo.Audit.Tests;

public sealed record StoredRecord(AuditOperationInfo Operation, AuditEvent Event, AuditMetadata Metadata);

/// <summary>An in-memory "database": pending records become committed only when the owning transaction commits.</summary>
public sealed class MemoryDb
{
    private readonly object _gate = new();
    private readonly List<StoredRecord> _pending = [];

    public List<StoredRecord> Committed { get; } = [];

    public List<AuditFailure> Failures { get; } = [];

    /// <summary>Faults the next failure writes with an exception (A10).</summary>
    public int FailNextFailureWrites { get; set; }

    public bool FailEveryFailureWrite { get; set; }

    public void Add(StoredRecord record)
    {
        lock (_gate)
            _pending.Add(record);
    }

    public void Commit()
    {
        lock (_gate)
        {
            Committed.AddRange(_pending);
            _pending.Clear();
        }
    }

    public void Rollback()
    {
        lock (_gate)
            _pending.Clear();
    }
}

public sealed class MemoryAuditStore(MemoryDb db, string key) : IAuditStore
{
    public string StoreKey => key;

    public void Append(AuditOperationInfo operation, AuditEvent auditEvent, AuditMetadata metadata)
        => db.Add(new StoredRecord(operation, auditEvent, metadata));

    public Task<Either<Exception, Unit>> WriteFailureAsync(AuditFailure failure, CancellationToken cancellationToken)
    {
        if (db.FailEveryFailureWrite || db.FailNextFailureWrites-- > 0)
            return Task.FromResult(Left<Exception, Unit>(new InvalidOperationException("store down")));
        db.Failures.Add(failure);
        return Task.FromResult(Right<Exception, Unit>(Unit.Default));
    }
}

public sealed class MemoryBoundary(string? storeKey) : ITransactionBoundary
{
    public Guid TransactionId { get; } = Guid.NewGuid();
    public string? StoreKey { get; } = storeKey;
    public IsolationLevel? IsolationLevel => null;
    public bool IsRollbackOnly { get; private set; }
    public Exception? RollbackReason { get; private set; }
    public TransactionCompletionState State { get; set; }

    public void MarkRollbackOnly(Exception? reason = null)
    {
        IsRollbackOnly = true;
        RollbackReason ??= reason;
    }

    public Task<Either<Exception, Unit>> CheckpointAsync(CancellationToken cancellationToken = default)
        => Task.FromResult(Right<Exception, Unit>(Unit.Default));
}

public sealed class MemoryProvider(MemoryDb db, string defaultKey) : ITransactionProvider
{
    public async Task<Either<Exception, TResult>> ExecuteInTransactionAsync<TResult>(
        TransactionOptions options,
        Func<ITransactionBoundary, CancellationToken, Task<Either<Exception, TResult>>> action,
        CancellationToken cancellationToken = default)
    {
        var boundary = new MemoryBoundary(options.StoreKey ?? defaultKey);
        var result = await action(boundary, cancellationToken);
        if (boundary.IsRollbackOnly || result.IsLeft)
        {
            db.Rollback();
            boundary.State = TransactionCompletionState.RolledBack;
        }
        else
        {
            db.Commit();
            boundary.State = TransactionCompletionState.Committed;
        }

        return result;
    }

    public bool IsTransientFailure(Exception exception, TransactionCompletionState completionState) => exception is TimeoutException;
}

public sealed class MemoryHost : IAsyncDisposable
{
    public const string Key = "mem";

    public MemoryHost(Action<TransactionalOptions>? transactional = null, bool requireRecords = true)
    {
        
        Services.AddSingleton(Db);
        Services.AddScoped<ITransactionProvider>(sp => new MemoryProvider(sp.GetRequiredService<MemoryDb>(), Key));
        Services.AddTransactionalExecution(o =>
        {
            o.DefaultStoreKey = Key;
            o.Retry.BaseDelay = TimeSpan.FromMilliseconds(1);
            o.Retry.MaxDelay = TimeSpan.FromMilliseconds(2);
            o.Retry.UseJitter = false;
            transactional?.Invoke(o);
        });
        Services.AddNevoAudit(audit => audit
            .Configure(o => o.ApplicationContext = "unit")
            .AddStore(new AuditStoreRegistration(Key, requireRecords), sp => new MemoryAuditStore(sp.GetRequiredService<MemoryDb>(), Key)));
        Provider = Services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
    }

    public MemoryDb Db { get; } = new();

    public ServiceCollection Services { get; } = [];

    public ServiceProvider Provider { get; }

    public AsyncServiceScope Scope() => Provider.CreateAsyncScope();

    public ValueTask DisposeAsync() => Provider.DisposeAsync();
}
