using System.Collections.Concurrent;
using System.Data;
using System.Data.Common;
using System.Linq.Expressions;
using LanguageExt;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using NEvo.Audit;
using NEvo.Audit.EntityFramework;
using NEvo.Transactions;
using NEvo.Iam.Persistence;
using NEvo.Messaging.Cqrs.Commands;
using NEvo.Messaging.Events;
using NEvo.Messaging.Handling;
using NEvo.Messaging.Transactions;

namespace NEvo.Iam.Tests;

/// <summary>
/// Full DI composition over a SQLite <b>file</b> database: messaging, CQRS, events, transactional messaging with the EF
/// provider, and NEvo.Iam with test entities, test IAM handlers and fault-injection interceptors.
/// </summary>
public sealed class IamTestHost : IAsyncDisposable
{
    private readonly string _path;
    private readonly bool _ownsFile;

    private readonly bool _sqlServer;

    /// <param name="path">A database file shared with other hosts and owned by the caller; null creates a new one, deleted on dispose.</param>
    /// <param name="sqlServer">The connection string of a SQL Server database owned by the caller, instead of SQLite.</param>
    public IamTestHost(string? path = null, string? sqlServer = null)
    {
        _sqlServer = sqlServer is not null;
        _ownsFile = path is null && !_sqlServer;
        _path = path ?? Path.Combine(Path.GetTempPath(), $"nevo-iam-{Guid.NewGuid():N}.db");
        ConnectionString = sqlServer ?? $"Data Source={_path};Default Timeout=10;Pooling=False";
    }

    public string DatabasePath => _path;

    /// <summary>Additional EF interceptors of IamDbContext (added before <see cref="Build"/>).</summary>
    public List<Microsoft.EntityFrameworkCore.Diagnostics.IInterceptor> Interceptors { get; } = [];

    public string ConnectionString { get; }

    public ServiceCollection Services { get; } = new();

    public ServiceProvider Provider { get; private set; } = default!;

    public CommandFaults Faults { get; } = new();

    public CommitFaults Commits { get; } = new();

    public BeginFaults Begins { get; } = new();

    public Timeline Timeline { get; } = new();

    public CompilationScope Compilations => new(ConnectionString);

    public static IConfiguration Configuration(params (string Key, string Value)[] values)
        => new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>(
                values.Select(v => new KeyValuePair<string, string?>(v.Key, v.Value))
                    .Prepend(new KeyValuePair<string, string?>("Iam:ApplicationSource", "tests"))))
            .Build();

    /// <summary>Messaging, CQRS, events and transactional messaging (retry: immediate, no jitter).</summary>
    public IamTestHost WithMessaging(Action<TransactionalMessagingOptions>? configure = null)
    {
        Services.AddLogging();
        Services.AddMessages();
        Services.AddCommands();
        Services.AddEvents(o => o.ForEvent<SiblingsHappened>(EventExecutionMode.Parallel));
        Services.AddTransactionalMessaging(o =>
        {
            o.Retry.BaseDelay = TimeSpan.FromMilliseconds(1);
            o.Retry.MaxDelay = TimeSpan.FromMilliseconds(5);
            o.Retry.UseJitter = false;
            o.Retry.MaxRetryAttempts = 2;
            configure?.Invoke(o);
        });
        Services.AddEntityFrameworkMessageTransactions();
        Services.Configure<MessageHandlerExtractorConfiguration>(o =>
        {
            foreach (var type in TestHandlers.All)
                o.Handlers.Add(type);
        });
        return this;
    }

    /// <summary><c>AddNevoIam</c> with the test model, the test IAM handlers and the test interceptors.</summary>
    public IamTestHost WithIam(Action<IamBuilder>? configure = null, bool useDbContext = true, IConfiguration? configuration = null)
    {
        Services.AddSingleton<IIamModelContributor, TestModelContributor>();
        Services.AddNevoIam(configuration ?? Configuration(), iam =>
        {
            if (useDbContext)
            {
                iam.UseDbContext(ConfigureContext);
                iam.IgnoreChangesOf<TestToken>();
            }

            foreach (var handler in TestHandlers.Audited)
                Register(iam, handler);
            configure?.Invoke(iam);
        });
        return this;
    }

    public void ConfigureContext(Microsoft.EntityFrameworkCore.DbContextOptionsBuilder options)
    {
        if (_sqlServer)
            options.UseSqlServer(ConnectionString);
        else
            options.UseSqlite(ConnectionString).AddInterceptors(new DeferredBegin());

        options.AddInterceptors(Begins, Commits, Faults, Timeline, CompilationCounter.Shared)
            .AddInterceptors(Interceptors)
            // The audit interceptor is a singleton interceptor per host (part of EF's internal service-provider key); a test run builds many hosts.
            .ConfigureWarnings(w => w.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning));
    }

    public IamTestHost Build()
    {
        Provider = Services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        // A failure is audited best-effort, within a time limit that a loaded machine can pass. The tests read those records.
        if (Provider.GetService<IOptions<AuditOptions>>() is { } audit)
            audit.Value.FailureWriteTimeout = TimeSpan.FromSeconds(60);
        using var db = Provider.GetRequiredService<IDbContextFactory<IamDbContext>>().CreateDbContext();
        db.Database.EnsureCreated();
        return this;
    }

    /// <summary>Runs the startup validators (as the host does on start).</summary>
    public void ValidateOnStart() => Provider.GetRequiredService<IStartupValidator>().Validate();

    public AsyncServiceScope Scope() => Provider.CreateAsyncScope();

    public async Task<Either<Exception, Unit>> Dispatch(Command command, CancellationToken token = default)
    {
        await using var scope = Scope();
        return await scope.ServiceProvider.GetRequiredService<ICommandDispatcher>().DispatchAsync(command, token);
    }

    public async Task<Either<Exception, Unit>> Publish(Event @event, CancellationToken token = default)
    {
        await using var scope = Scope();
        return await scope.ServiceProvider.GetRequiredService<IEventPublisher>().PublishAsync(@event, token);
    }

    /// <summary>A fresh DI scope with a new, read-only IamDbContext.</summary>
    public T Read<T>(Func<IamDbContext, T> read)
    {
        using var scope = Provider.CreateScope();
        using var db = scope.ServiceProvider.GetRequiredService<IDbContextFactory<IamDbContext>>().CreateDbContext();
        return read(db);
    }

    internal List<AuditRecord> Audits() => Read(db => db.AuditRecords().ToList());

    public List<TestRole> Roles() => Read(db => db.Set<TestRole>().AsNoTracking().OrderBy(r => r.Id).ToList());

    internal List<AuditRecord> Failures() => Audits().Where(a => a.Outcome != AuditOutcome.Succeeded).ToList();

    /// <summary>Seeds rows through an IAM operation (the only write path).</summary>
    public async Task Seed(params TestRole[] roles)
    {
        await using var scope = Scope();
        var result = await scope.ServiceProvider.GetRequiredService<IAuditedExecutor>().ExecuteAsync<IServiceProvider, Unit>(
            "test.seed", new TransactionPolicy(StoreKey: IamPersistence.StoreKey), (inner, _) =>
            {
                inner.GetRequiredService<IamDbContext>().AddRange(roles);
                inner.GetRequiredService<IAuditLog>().Record(new AuditEvent("test.seed"));
                return Task.FromResult<Either<Exception, Unit>>(Unit.Default);
            });
        result.IsRight.Should().BeTrue(result.Match(_ => "", e => e.ToString()));
        Faults.Reset();
        Timeline.Clear();
    }

    public async ValueTask DisposeAsync()
    {
        if (Provider is not null)
            await Provider.DisposeAsync();
        SqliteConnection.ClearAllPools();
        if (_ownsFile)
            try { File.Delete(_path); } catch (IOException) { }
    }

    private static void Register(IamBuilder iam, Type handler)
        => typeof(IamBuilder).GetMethod(nameof(IamBuilder.AddOperationHandler), System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .MakeGenericMethod(handler).Invoke(iam, []);
}

/// <summary>SQLite file databases: deferred BEGIN, so an outer transaction does not hold a write lock before it writes.</summary>
public sealed class DeferredBegin : DbTransactionInterceptor
{
    public override InterceptionResult<DbTransaction> TransactionStarting(DbConnection connection, TransactionStartingEventData eventData, InterceptionResult<DbTransaction> result)
        => InterceptionResult<DbTransaction>.SuppressWithResult(((SqliteConnection)connection).BeginTransaction(IsolationLevel.Serializable, deferred: true));

    public override ValueTask<InterceptionResult<DbTransaction>> TransactionStartingAsync(DbConnection connection, TransactionStartingEventData eventData, InterceptionResult<DbTransaction> result, CancellationToken cancellationToken = default)
        => new(TransactionStarting(connection, eventData, result));
}

/// <summary>Injects faults into audit INSERT commands (armed for a number of executions).</summary>
public sealed class CommandFaults : DbCommandInterceptor
{
    private int _auditInsertFaults;

    public void FailAuditInserts(int times = 1) => Volatile.Write(ref _auditInsertFaults, times);

    public void Reset() => Volatile.Write(ref _auditInsertFaults, 0);

    public override InterceptionResult<DbDataReader> ReaderExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
    {
        Fault(command);
        return result;
    }

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        Fault(command);
        return new(result);
    }

    public override InterceptionResult<int> NonQueryExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<int> result)
    {
        Fault(command);
        return result;
    }

    public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        Fault(command);
        return new(result);
    }

    private void Fault(DbCommand command)
    {
        if (!command.CommandText.Contains("INSERT INTO \"audit_records\"", StringComparison.Ordinal))
            return;

        while (true)
        {
            var remaining = Volatile.Read(ref _auditInsertFaults);
            if (remaining <= 0)
                return;
            if (Interlocked.CompareExchange(ref _auditInsertFaults, remaining - 1, remaining) == remaining)
                throw new InvalidOperationException("Injected audit insert fault.");
        }
    }
}

public enum CommitFault
{
    None,
    CommitThenThrow,
    ThrowWithoutCommit,
    CancelDuringCommit
}

/// <summary>Fails the BEGIN of the n-th transaction started after arming (before the transaction exists).</summary>
public sealed class BeginFaults : DbTransactionInterceptor
{
    private int _remaining;

    public void FailNthBegin(int n) => Volatile.Write(ref _remaining, n);

    public override InterceptionResult<DbTransaction> TransactionStarting(DbConnection connection, TransactionStartingEventData eventData, InterceptionResult<DbTransaction> result)
    {
        Fault();
        return result;
    }

    public override ValueTask<InterceptionResult<DbTransaction>> TransactionStartingAsync(DbConnection connection, TransactionStartingEventData eventData, InterceptionResult<DbTransaction> result, CancellationToken cancellationToken = default)
    {
        Fault();
        return new(result);
    }

    private void Fault()
    {
        if (Volatile.Read(ref _remaining) <= 0)
            return;
        if (Interlocked.Decrement(ref _remaining) == 0)
            throw new InvalidOperationException("Injected BEGIN fault.");
    }
}

/// <summary>One-shot COMMIT faults.</summary>
public sealed class CommitFaults : DbTransactionInterceptor
{
    private int _armed;

    public CommitFault Mode { get; private set; }

    public CancellationTokenSource? Cancellation { get; private set; }

    public void Arm(CommitFault mode, CancellationTokenSource? cancellation = null)
    {
        Mode = mode;
        Cancellation = cancellation;
        Volatile.Write(ref _armed, mode == CommitFault.None ? 0 : 1);
    }

    public override InterceptionResult TransactionCommitting(DbTransaction transaction, TransactionEventData eventData, InterceptionResult result)
    {
        BeforeCommit(CancellationToken.None);
        return result;
    }

    public override ValueTask<InterceptionResult> TransactionCommittingAsync(DbTransaction transaction, TransactionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default)
    {
        BeforeCommit(cancellationToken);
        return new(result);
    }

    public override void TransactionCommitted(DbTransaction transaction, TransactionEndEventData eventData) => AfterCommit();

    public override Task TransactionCommittedAsync(DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default)
    {
        AfterCommit();
        return Task.CompletedTask;
    }

    private void BeforeCommit(CancellationToken token)
    {
        if (Mode == CommitFault.ThrowWithoutCommit && Interlocked.Exchange(ref _armed, 0) == 1)
            throw new TimeoutException("Injected COMMIT fault (not committed).");

        if (Mode == CommitFault.CancelDuringCommit && Interlocked.Exchange(ref _armed, 0) == 1)
        {
            Cancellation!.Cancel();
            token.ThrowIfCancellationRequested();
            throw new OperationCanceledException(token);
        }
    }

    private void AfterCommit()
    {
        if (Mode == CommitFault.CommitThenThrow && Interlocked.Exchange(ref _armed, 0) == 1)
            throw new TimeoutException("Injected COMMIT fault (committed).");
    }
}

/// <summary>Ordered log of transaction completions and executed commands.</summary>
public sealed class Timeline : DbCommandInterceptor, IDbTransactionInterceptor
{
    private readonly ConcurrentQueue<string> _events = new();

    public IReadOnlyList<string> Events => [.. _events];

    public void Clear() => _events.Clear();

    public override DbDataReader ReaderExecuted(DbCommand command, CommandExecutedEventData eventData, DbDataReader result)
    {
        Record(command, eventData);
        return result;
    }

    public override ValueTask<DbDataReader> ReaderExecutedAsync(DbCommand command, CommandExecutedEventData eventData, DbDataReader result, CancellationToken cancellationToken = default)
    {
        Record(command, eventData);
        return new(result);
    }

    public override int NonQueryExecuted(DbCommand command, CommandExecutedEventData eventData, int result)
    {
        Record(command, eventData);
        return result;
    }

    public override ValueTask<int> NonQueryExecutedAsync(DbCommand command, CommandExecutedEventData eventData, int result, CancellationToken cancellationToken = default)
    {
        Record(command, eventData);
        return new(result);
    }

    public override object? ScalarExecuted(DbCommand command, CommandExecutedEventData eventData, object? result)
    {
        Record(command, eventData);
        return result;
    }

    public override ValueTask<object?> ScalarExecutedAsync(DbCommand command, CommandExecutedEventData eventData, object? result, CancellationToken cancellationToken = default)
    {
        Record(command, eventData);
        return new(result);
    }

    public void TransactionRolledBack(DbTransaction transaction, TransactionEndEventData eventData) => _events.Enqueue("ROLLBACK");

    public Task TransactionRolledBackAsync(DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default)
    {
        _events.Enqueue("ROLLBACK");
        return Task.CompletedTask;
    }

    public void TransactionCommitted(DbTransaction transaction, TransactionEndEventData eventData) => _events.Enqueue("COMMIT");

    public Task TransactionCommittedAsync(DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default)
    {
        _events.Enqueue("COMMIT");
        return Task.CompletedTask;
    }

    private void Record(DbCommand command, CommandExecutedEventData eventData)
    {
        var text = command.CommandText;
        if (text.Contains("INSERT INTO \"audit_records\"", StringComparison.Ordinal))
            _events.Enqueue("INSERT audit_records");
        else if (text.Contains("DELETE FROM \"Roles\"", StringComparison.Ordinal) || text.Contains("DELETE FROM \"r\"", StringComparison.Ordinal) || text.StartsWith("DELETE", StringComparison.Ordinal) && text.Contains("Roles", StringComparison.Ordinal))
            _events.Enqueue($"DELETE Roles ({eventData.CommandSource})");
        else if (text.Contains("UPDATE \"Roles\"", StringComparison.Ordinal))
            _events.Enqueue($"UPDATE Roles ({eventData.CommandSource})");
    }
}

/// <summary>
/// Compilation-count diagnostic: the expression interceptor runs only when a query is compiled.
/// Query-expression interceptors are singleton interceptors and part of EF's internal service-provider key,
/// so one shared instance is used (a per-host instance would create a provider per host) and counts are kept per database.
/// </summary>
public sealed class CompilationCounter : IQueryExpressionInterceptor
{
    public static CompilationCounter Shared { get; } = new();

    private readonly ConcurrentDictionary<string, int> _counts = new(StringComparer.Ordinal);

    public int CountFor(string connectionString) => _counts.TryGetValue(connectionString, out var count) ? count : 0;

    public Expression QueryCompilationStarting(Expression queryExpression, QueryExpressionEventData eventData)
    {
        var connection = eventData.Context?.Database.GetConnectionString();
        if (connection is not null)
        {
            _counts.AddOrUpdate(connection, 1, static (_, count) => count + 1);
        }

        return queryExpression;
    }
}

public readonly record struct CompilationScope(string ConnectionString)
{
    public int Count => CompilationCounter.Shared.CountFor(ConnectionString);
}
