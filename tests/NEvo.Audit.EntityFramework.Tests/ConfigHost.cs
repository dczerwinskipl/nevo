using System.Collections.Concurrent;
using System.Data;
using System.Data.Common;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NEvo.Audit.EntityFramework;
using NEvo.Transactions;

namespace NEvo.Audit.EntityFramework.Tests;

/// <summary>Deferred BEGIN: an outer transaction does not hold a write lock before it writes.</summary>
public sealed class DeferredBegin : DbTransactionInterceptor
{
    public override InterceptionResult<DbTransaction> TransactionStarting(
        DbConnection connection, TransactionStartingEventData eventData, InterceptionResult<DbTransaction> result)
        => InterceptionResult<DbTransaction>.SuppressWithResult(((SqliteConnection)connection).BeginTransaction(IsolationLevel.Serializable, deferred: true));

    public override ValueTask<InterceptionResult<DbTransaction>> TransactionStartingAsync(
        DbConnection connection, TransactionStartingEventData eventData, InterceptionResult<DbTransaction> result, CancellationToken cancellationToken = default)
        => new(TransactionStarting(connection, eventData, result));
}

/// <summary>Records every command sent to the database and injects faults (the spy of A17/A21/A23).</summary>
public sealed class CommandSpy : DbCommandInterceptor
{
    private readonly ConcurrentQueue<string> _commands = new();
    private int _failAuditInserts;

    public string[] Commands => [.. _commands];

    public void Clear() => _commands.Clear();

    public void FailNextAuditInserts(int count) => Volatile.Write(ref _failAuditInserts, count);

    public override InterceptionResult<DbDataReader> ReaderExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
    {
        Seen(command);
        return result;
    }

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        Seen(command);
        return new(result);
    }

    public override InterceptionResult<int> NonQueryExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<int> result)
    {
        Seen(command);
        return result;
    }

    public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        Seen(command);
        return new(result);
    }

    private void Seen(DbCommand command)
    {
        var text = command.CommandText;
        _commands.Enqueue(text);
        if (text.Contains("INSERT INTO \"audit_records\"", StringComparison.OrdinalIgnoreCase) && Volatile.Read(ref _failAuditInserts) > 0
            && Interlocked.Decrement(ref _failAuditInserts) >= 0)
        {
            throw new Microsoft.EntityFrameworkCore.DbUpdateException("Injected audit insert fault.", new InvalidOperationException("fault"));
        }
    }
}

/// <summary>The commit faults of A9/A18.</summary>
public enum CommitFault { None, ThrowWithoutCommit, CommitThenThrow }

public sealed class CommitFaults : DbTransactionInterceptor
{
    private int _armed;

    public CommitFault Mode { get; private set; }

    public void Arm(CommitFault mode)
    {
        Mode = mode;
        Volatile.Write(ref _armed, mode == CommitFault.None ? 0 : 1);
    }

    public override InterceptionResult TransactionCommitting(DbTransaction transaction, TransactionEventData eventData, InterceptionResult result)
    {
        if (Mode == CommitFault.ThrowWithoutCommit && Interlocked.Exchange(ref _armed, 0) == 1)
            throw new TimeoutException("Injected COMMIT fault (not committed).");
        return result;
    }

    public override ValueTask<InterceptionResult> TransactionCommittingAsync(
        DbTransaction transaction, TransactionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default)
        => new(TransactionCommitting(transaction, eventData, result));

    public override void TransactionCommitted(DbTransaction transaction, TransactionEndEventData eventData)
    {
        if (Mode == CommitFault.CommitThenThrow && Interlocked.Exchange(ref _armed, 0) == 1)
            throw new TimeoutException("Injected COMMIT fault (committed).");
    }

    public override Task TransactionCommittedAsync(DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default)
    {
        TransactionCommitted(transaction, eventData);
        return Task.CompletedTask;
    }
}

/// <summary>Collects log messages so tests can assert warnings.</summary>
public sealed class LogCollector : ILoggerProvider
{
    public ConcurrentQueue<(LogLevel Level, string Message)> Entries { get; } = new();

    public ILogger CreateLogger(string categoryName) => new Collecting(this);

    public void Dispose()
    {
    }

    private sealed class Collecting(LogCollector owner) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => owner.Entries.Enqueue((logLevel, formatter(state, exception)));
    }
}

/// <summary>
/// DI composition over a SQLite <b>file</b> database with real transactions: <see cref="ConfigDbContext"/> on store
/// <c>config</c> with an audit log, the audit runtime, and fault-injection interceptors.
/// </summary>
public sealed class ConfigHost : IAsyncDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"nevo-audit-{Guid.NewGuid():N}.db");
    private readonly string _otherPath = Path.Combine(Path.GetTempPath(), $"nevo-audit-other-{Guid.NewGuid():N}.db");

    private readonly DeferredBegin _deferred = new();

    public ConfigHost()
    {
        ConnectionString = $"Data Source={_path};Default Timeout=10;Pooling=False";
        OtherConnectionString = $"Data Source={_otherPath};Default Timeout=10;Pooling=False";
        Services.AddLogging(b => b.AddProvider(Logs).SetMinimumLevel(LogLevel.Debug));
    }

    public const string Store = "config";

    public string ConnectionString { get; }

    public string OtherConnectionString { get; }

    public ServiceCollection Services { get; } = new();

    public ServiceProvider Provider { get; private set; } = default!;

    /// <summary>Extra startup validation of other packages (run by <see cref="Build"/> like the host does on start).</summary>
    public List<Action<IServiceProvider>> StartupChecks { get; } = [];

    public CommandSpy Spy { get; } = new();

    public CommitFaults Commits { get; } = new();

    public LogCollector Logs { get; } = new();

    /// <summary>Registers the config context, its store, the transactional defaults and the audit log.</summary>
    public ConfigHost WithAudit(
        Action<EntityFrameworkAuditLogBuilder<ConfigDbContext>>? configure = null,
        Action<Microsoft.Extensions.DependencyInjection.NevoAuditBuilder>? more = null,
        Action<TransactionalOptions>? transactional = null)
    {
        Services.AddDbContext<ConfigDbContext>(o => o.UseSqlite(ConnectionString).AddInterceptors(_deferred, Spy, Commits).ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.CoreEventId.ManyServiceProvidersCreatedWarning)));
        Services.AddEntityFrameworkTransactions<ConfigDbContext>(Store);
        Services.AddTransactionalExecution(o =>
        {
            o.DefaultStoreKey = Store;
            o.Retry.BaseDelay = TimeSpan.FromMilliseconds(1);
            o.Retry.MaxDelay = TimeSpan.FromMilliseconds(5);
            o.Retry.UseJitter = false;
            transactional?.Invoke(o);
        });
        Services.AddNevoAudit(audit =>
        {
            audit.Configure(o => o.ApplicationContext = "tests").AddEntityFrameworkLog<ConfigDbContext>(configure);
            more?.Invoke(audit);
        });
        return this;
    }

    /// <summary>A second store with its own context and log (A5).</summary>
    public ConfigHost WithOtherStore(string key = "other", Action<EntityFrameworkAuditLogBuilder<OtherDbContext>>? configure = null)
    {
        Services.AddDbContext<OtherDbContext>(o => o.UseSqlite(OtherConnectionString).AddInterceptors(_deferred).ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.CoreEventId.ManyServiceProvidersCreatedWarning)));
        Services.AddEntityFrameworkTransactions<OtherDbContext>(key);
        Services.AddNevoAudit(audit => audit.AddEntityFrameworkLog<OtherDbContext>(configure));
        return this;
    }

    public ConfigHost Build()
    {
        Provider = Services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        Provider.GetRequiredService<IOptions<EfAuditLogStartup>>().Value.ToString();
        foreach (var check in StartupChecks)
            check(Provider);
        using (var scope = Provider.CreateScope())
            scope.ServiceProvider.GetRequiredService<ConfigDbContext>().Database.EnsureCreated();
        using (var scope = Provider.CreateScope())
            scope.ServiceProvider.GetService<OtherDbContext>()?.Database.EnsureCreated();

        Spy.Clear();
        return this;
    }

    public AsyncServiceScope Scope() => Provider.CreateAsyncScope();

    /// <summary>Runs <paramref name="read"/> on a fresh scope's context (the "fresh-scope re-read").</summary>
    public T Read<T>(Func<ConfigDbContext, T> read)
    {
        using var scope = Provider.CreateScope();
        return read(scope.ServiceProvider.GetRequiredService<ConfigDbContext>());
    }

    public List<AuditRecord> Audits() => Read(db => db.AuditRecords().ToList().OrderBy(r => r.RecordedAt).ToList());

    public List<AuditRecord> Failures() => Audits().Where(a => a.Source == AuditRecordSource.FinalOutcome).ToList();

    public List<Setting> Settings() => Read(db => db.Settings.AsNoTracking().ToList());

    public async ValueTask DisposeAsync()
    {
        if (Provider is not null)
            await Provider.DisposeAsync();
        SqliteConnection.ClearAllPools();
        try { File.Delete(_path); } catch (IOException) { }
        try { File.Delete(_otherPath); } catch (IOException) { }
    }
}

public static class ConfigHostSeed
{
    /// <summary>Saves a change made against version 1 of a row that does not exist in that version: a real lost conflict.</summary>
    public static void ChangeStaleRow(this ConfigDbContext db)
    {
        var stale = new Versioned { Id = 1, Version = 1 };
        db.Attach(stale);
        stale.Text = "mine";
        stale.Version = 2;
    }

    /// <summary>Inserts settings with trusted SQL, so no audit event captures their values (the "stored before" state of A19).</summary>
    public static void SeedSettings(this ConfigHost host, params Setting[] settings)
    {
        using var connection = new SqliteConnection(host.ConnectionString);
        connection.Open();
        foreach (var setting in settings)
        {
            using var command = connection.CreateCommand();
            command.CommandText = "INSERT INTO \"Settings\" (\"Id\", \"IsSecret\", \"Name\", \"Value\") VALUES ($id, $secret, $name, $value)";
            command.Parameters.AddWithValue("$id", setting.Id.ToString().ToUpperInvariant());
            command.Parameters.AddWithValue("$secret", setting.IsSecret ? 1 : 0);
            command.Parameters.AddWithValue("$name", setting.Name);
            command.Parameters.AddWithValue("$value", setting.Value);
            command.ExecuteNonQuery();
        }
    }
}
