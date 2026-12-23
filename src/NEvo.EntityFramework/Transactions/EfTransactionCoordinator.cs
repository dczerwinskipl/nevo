using System.Data.Common;
using LanguageExt;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using NEvo.Core;

namespace NEvo.EntityFramework.Transactions;

internal sealed class EfTransactionCoordinator(
    IServiceProvider serviceProvider,
    EfStoreRegistry registry,
    IEfConnectionScope connectionScope) : IEfTransactionCoordinator
{
    private readonly IServiceProvider _serviceProvider = Check.Null(serviceProvider);
    private readonly EfStoreRegistry _registry = Check.Null(registry);
    private readonly IEfConnectionScope _connectionScope = Check.Null(connectionScope);
    private readonly List<(DbContext Db, string Key)> _known = [];
    private EfTransaction? _current;
    private int _completing;

    public IEfTransaction? CurrentTransaction => _current;

    /// <summary>True while the coordinator itself begins, commits or rolls back (the per-scope "completing" flag).</summary>
    internal bool IsCompleting => Volatile.Read(ref _completing) > 0;

    private CompletingScope Completing() => new(this);

    private readonly struct CompletingScope : IDisposable
    {
        private readonly EfTransactionCoordinator _owner;

        public CompletingScope(EfTransactionCoordinator owner)
        {
            _owner = owner;
            Interlocked.Increment(ref owner._completing);
        }

        public void Dispose() => Interlocked.Decrement(ref _owner._completing);
    }

    public Task<Either<Exception, Unit>> ExecuteInTransactionAsync(
        EfTransactionOptions options,
        Func<IEfTransaction, CancellationToken, Task<Either<Exception, Unit>>> action,
        CancellationToken cancellationToken = default) =>
        ExecuteInTransactionAsync<Unit>(options, action, cancellationToken);

    public async Task<Either<Exception, TResult>> ExecuteInTransactionAsync<TResult>(
        EfTransactionOptions options,
        Func<IEfTransaction, CancellationToken, Task<Either<Exception, TResult>>> action,
        CancellationToken cancellationToken = default)
    {
        Check.Null(options);
        Check.Null(action);

        if (_current is not null)
            return new EfTransactionGuaranteeException(
                "A local transaction is already active in this scope; nested participants must join it instead of starting a new one.");

        DbContext? primary;
        EfStoreDescriptor store;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            store = _registry.Find(options.StoreKey)
                ?? throw new EfTransactionConfigurationException(
                    $"No DbContext or shared connection is registered for store '{EfStoreRegistry.Normalize(options.StoreKey)}'.");
            primary = ResolvePrimary(store, options.StoreKey);
        }
        catch (Exception ex)
        {
            return ex;
        }

        var strategy = primary?.Database.CreateExecutionStrategy();
        if (strategy is { RetriesOnFailure: true })
        {
            // A single attempt runs under the strategy so EF allows user-managed transactions. No exception escapes
            // the delegate (the attempt captures everything as Either), so the strategy never replays it.
            Either<Exception, TResult> captured = new InvalidOperationException("The execution strategy did not run the transaction.");
            try
            {
                await strategy.ExecuteAsync(async ct =>
                {
                    captured = await RunAttemptAsync(store, primary, options, action, ct);
                    return 0;
                }, cancellationToken);
            }
            catch (Exception ex)
            {
                return ex;
            }

            return captured;
        }

        return await RunAttemptAsync(store, primary, options, action, cancellationToken);
    }

    public void EnlistDbContext(DbContext dbContext, string? storeKey = null)
    {
        Check.Null(dbContext);
        var key = EfStoreRegistry.Normalize(storeKey);
        EfCommitOwnershipInterceptor.Register(dbContext, this);
        lock (_known)
        {
            if (!_known.Any(k => ReferenceEquals(k.Db, dbContext))) _known.Add((dbContext, key));
        }

        if (_current is { } tx) JoinActive(tx, dbContext, key);
    }

    public void EnsureEnlisted(DbContext dbContext, string? storeKey = null)
    {
        Check.Null(dbContext);
        EfCommitOwnershipInterceptor.Register(dbContext, this);
        if (_current is not { } tx) return;
        JoinActive(tx, dbContext, EfStoreRegistry.Normalize(storeKey));
    }

    /// <summary>
    /// True when a transaction is active on another connection than <paramref name="dbContext"/> uses, and the context is registered
    /// for another store than the transaction: by configuration the two never commit together (DEC-35). Contexts on the connection of
    /// the transaction, and unregistered ones, are left to <see cref="EnsureEnlisted"/>.
    /// </summary>
    internal bool IsOutsideActiveTransaction(DbContext dbContext)
    {
        Check.Null(dbContext);
        return _current is { } tx
               && !ReferenceEquals(dbContext.Database.GetDbConnection(), tx.Connection)
               && _registry.FindStoreKey(dbContext.GetType()) is { } key
               && key != EfStoreRegistry.Normalize(tx.StoreKey);
    }

    public bool IsTransientFailure(Exception exception, EfTransactionCompletionState completionState)
    {
        if (completionState != EfTransactionCompletionState.RolledBack) return false;

        for (var current = exception; current is not null; current = current.InnerException)
        {
            switch (current)
            {
                case OperationCanceledException:
                case EfTransactionGuaranteeException:
                case EfTransactionConfigurationException:
                case EfTransactionCommitOutcomeUncertainException:
                case DbUpdateConcurrencyException:
                    return false;
                case DbException { IsTransient: true }:
                case TimeoutException:
                    return true;
            }
        }

        return false;
    }

    private static void JoinActive(EfTransaction tx, DbContext dbContext, string key)
    {
        if (key != EfStoreRegistry.Normalize(tx.StoreKey))
            throw new EfTransactionGuaranteeException(
                $"DbContext '{dbContext.GetType().Name}' belongs to store '{key}' but the active transaction targets store '{EfStoreRegistry.Normalize(tx.StoreKey)}'.");

        tx.Enlist(dbContext);
    }

    private DbContext? ResolvePrimary(EfStoreDescriptor store, string? storeKey)
    {
        lock (_known)
        {
            var known = _known.FirstOrDefault(k => k.Key == store.Key).Db;
            if (known is not null) return known;
        }

        var type = store.ContextTypes.FirstOrDefault();
        if (type is null)
        {
            if (store.ConnectionFactory is null)
                throw new EfTransactionConfigurationException(
                    $"Store '{store.Key}' has neither a DbContext nor a shared connection registered.");
            return null;
        }

        var resolved = (DbContext)_serviceProvider.GetRequiredService(type);
        EfCommitOwnershipInterceptor.Register(resolved, this);
        return resolved;
    }

    private async Task<Either<Exception, TResult>> RunAttemptAsync<TResult>(
        EfStoreDescriptor store,
        DbContext? primary,
        EfTransactionOptions options,
        Func<IEfTransaction, CancellationToken, Task<Either<Exception, TResult>>> action,
        CancellationToken cancellationToken)
    {
        Resources? resources = null;
        Either<Exception, TResult> result;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            resources = await BeginAsync(store, primary, options, cancellationToken);
            var tx = resources.Tx;
            _current = tx;
            AttachKnown(tx, store.Key);

            result = await action(tx, cancellationToken);

            if (result.IsLeft)
            {
                var original = result.Match(_ => throw new InvalidOperationException(), left => left);
                return Compose<TResult>(original, await RollbackAsync(resources));
            }

            if (tx.IsRollbackOnly)
            {
                var aborted = new EfTransactionAbortedException(
                    tx.TransactionId, "The transaction was marked rollback-only and was rolled back.", tx.RollbackReason);
                return Compose<TResult>(aborted, await RollbackAsync(resources));
            }

            cancellationToken.ThrowIfCancellationRequested();

            var checkpoint = await tx.CheckpointAsync(cancellationToken);
            if (checkpoint.IsLeft)
            {
                var failure = checkpoint.Match(_ => throw new InvalidOperationException(), left => left);
                return Compose<TResult>(failure, await RollbackAsync(resources));
            }

            // Last chance to honour cancellation before COMMIT is submitted.
            cancellationToken.ThrowIfCancellationRequested();
        }
        catch (Exception ex)
        {
            if (resources is null)
            {
                _current = null;
                return ex;
            }

            return Compose<TResult>(ex, await RollbackAsync(resources));
        }

        return await CommitAsync(resources, result, cancellationToken);
    }

    private async Task<Resources> BeginAsync(
        EfStoreDescriptor store, DbContext? primary, EfTransactionOptions options, CancellationToken ct)
    {
        var iso = options.IsolationLevel;
        if (store.ConnectionFactory is not null)
        {
            var connection = _connectionScope.GetConnection(options.StoreKey);
            if (connection.State != System.Data.ConnectionState.Open) await connection.OpenAsync(ct);
            var dbTx = await connection.BeginTransactionAsync(iso ?? System.Data.IsolationLevel.Unspecified, ct);
            return new Resources(new EfTransaction(options.StoreKey, iso, connection, dbTx), null, dbTx, store);
        }

        var db = primary ?? throw new EfTransactionConfigurationException($"Store '{store.Key}' has no DbContext to open a transaction on.");
        IDbContextTransaction efTx;
        using (Completing())
        {
            efTx = iso is { } level
                ? await db.Database.BeginTransactionAsync(level, ct)
                : await db.Database.BeginTransactionAsync(ct);
        }

        var tx = new EfTransaction(options.StoreKey, iso, db.Database.GetDbConnection(), efTx.GetDbTransaction());
        tx.Enlist(db);
        return new Resources(tx, efTx, null, store);
    }

    private void AttachKnown(EfTransaction tx, string key)
    {
        (DbContext Db, string Key)[] known;
        lock (_known) { known = [.. _known.Where(k => k.Key == key)]; }

        foreach (var (db, _) in known)
        {
            try { tx.Enlist(db); }
            catch (ObjectDisposedException)
            {
                lock (_known) { _known.RemoveAll(k => ReferenceEquals(k.Db, db)); }
            }
        }
    }

    private async Task<Either<Exception, TResult>> CommitAsync<TResult>(
        Resources r, Either<Exception, TResult> result, CancellationToken ct)
    {
        try
        {
            using (Completing())
            {
                if (r.EfTx is not null) await r.EfTx.CommitAsync(ct);
                else await r.DbTx!.CommitAsync(ct);
            }
        }
        catch (Exception ex)
        {
            // COMMIT was submitted: the outcome is unknown. Never retried, original error preserved.
            r.Tx.State = EfTransactionCompletionState.CommitOutcomeUncertain;
            var cleanup = await CleanupAsync(r, clearTracker: true, discardConnection: true);
            return new EfTransactionCommitOutcomeUncertainException(
                r.Tx.TransactionId, "The commit outcome is uncertain: the transaction may or may not have been committed.", ex, cleanup);
        }

        r.Tx.State = EfTransactionCompletionState.Committed;
        // The commit is durable; a cleanup failure must not turn it into a failure, but the connection is suspect.
        await CleanupAsync(r, clearTracker: false, discardConnection: false, discardOnError: true);
        return result;
    }

    private async Task<Exception?> RollbackAsync(Resources r)
    {
        var errors = new List<Exception>();
        try
        {
            // Never cancellable: rollback must complete even when the caller was cancelled.
            using (Completing())
            {
                if (r.EfTx is not null) await r.EfTx.RollbackAsync(CancellationToken.None);
                else await r.DbTx!.RollbackAsync(CancellationToken.None);
            }
        }
        catch (Exception ex)
        {
            errors.Add(ex);
        }

        r.Tx.State = EfTransactionCompletionState.RolledBack;
        var cleanup = await CleanupAsync(r, clearTracker: true, discardConnection: errors.Count > 0);
        if (cleanup is not null) errors.Add(cleanup);

        return errors.Count switch
        {
            0 => null,
            1 => errors[0],
            _ => new AggregateException(errors)
        };
    }

    private async Task<Exception?> CleanupAsync(
        Resources r, bool clearTracker, bool discardConnection, bool discardOnError = false)
    {
        var errors = new List<Exception>();
        var participants = r.Tx.Participants;

        if (clearTracker)
        {
            foreach (var db in participants)
            {
                try { db.ChangeTracker.Clear(); }
                catch (Exception ex) { errors.Add(ex); }
            }
        }

        try
        {
            if (r.EfTx is not null) await r.EfTx.DisposeAsync();
            else if (r.DbTx is not null) await r.DbTx.DisposeAsync();
        }
        catch (Exception ex) { errors.Add(ex); }

        foreach (var db in participants)
        {
            try { db.Database.UseTransaction(null); }
            catch (ObjectDisposedException) { /* context already gone */ }
            catch (Exception ex) { errors.Add(ex); }
        }

        _current = null;

        if (r.Store.ConnectionFactory is not null && (discardConnection || (discardOnError && errors.Count > 0)))
            await _connectionScope.DiscardConnectionAsync(r.Tx.StoreKey);

        return errors.Count switch
        {
            0 => null,
            1 => errors[0],
            _ => new AggregateException(errors)
        };
    }

    private static Either<Exception, TResult> Compose<TResult>(Exception original, Exception? cleanup) =>
        cleanup is null ? original : new AggregateException(original, cleanup);

    private sealed record Resources(EfTransaction Tx, IDbContextTransaction? EfTx, DbTransaction? DbTx, EfStoreDescriptor Store);
}
