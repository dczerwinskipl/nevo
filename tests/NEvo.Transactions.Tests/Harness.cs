using System.Collections.Concurrent;
using System.Data;
using System.Data.Common;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NEvo.Messaging.Context;
using NEvo.Messaging.Events;
using NEvo.Messaging.Handling;

namespace NEvo.Transactions.Tests;

public sealed class Note
{
    public int Id { get; set; }
    public string Text { get; set; } = "";
}

public sealed class NotesDb(DbContextOptions<NotesDb> options) : DbContext(options)
{
    public DbSet<Note> Notes => Set<Note>();
}

/// <summary>Identity of a DI scope, to tell the caller's scope from a fresh one.</summary>
public sealed class ScopeMarker
{
    public Guid Id { get; } = Guid.NewGuid();
}

public delegate Task<Outcome> Work(IServiceProvider services, CancellationToken cancellationToken);

/// <summary>Messages whose handler runs <see cref="Body"/> in the handler's scope; the policy comes from the attribute.</summary>
public abstract record Probe(Work Body) : Command;
public sealed record DefaultProbe(Work Body) : Probe(Body);
[Transactional(TransactionPropagation.Required, Retry = TransactionRetryMode.Disabled)] public sealed record RequiredProbe(Work Body) : Probe(Body);
[Transactional(TransactionPropagation.Required, Retry = TransactionRetryMode.Enabled)] public sealed record RequiredRetryProbe(Work Body) : Probe(Body);
[Transactional(TransactionPropagation.Supports, Retry = TransactionRetryMode.Disabled)] public sealed record SupportsProbe(Work Body) : Probe(Body);
[Transactional(TransactionPropagation.Supports, Retry = TransactionRetryMode.Enabled)] public sealed record SupportsRetryProbe(Work Body) : Probe(Body);
[Transactional(TransactionPropagation.RequiresNew, Retry = TransactionRetryMode.Disabled)] public sealed record RequiresNewProbe(Work Body) : Probe(Body);
[Transactional(TransactionPropagation.RequiresNew, Retry = TransactionRetryMode.Enabled)] public sealed record RequiresNewRetryProbe(Work Body) : Probe(Body);
[Transactional(TransactionPropagation.Suppress, Retry = TransactionRetryMode.Disabled)] public sealed record SuppressProbe(Work Body) : Probe(Body);
[Transactional(TransactionPropagation.Suppress, Retry = TransactionRetryMode.Enabled)] public sealed record SuppressRetryProbe(Work Body) : Probe(Body);
[Transactional(TransactionPropagation.RequiresNew, IsolationLevel = IsolationLevel.Serializable, Retry = TransactionRetryMode.Enabled)]
public sealed record AttributedProbe(Work Body) : Probe(Body);
[Transactional(TransactionPropagation.Required, IsolationLevel = IsolationLevel.ReadUncommitted)]
public sealed record ReadUncommittedProbe(Work Body) : Probe(Body);

public sealed class ProbeHandler<T>(IServiceProvider services) : ICommandHandler<T> where T : Probe
{
    public Task<Outcome> HandleAsync(T command, IMessageContext context, CancellationToken cancellationToken)
        => command.Body(services, cancellationToken);
}

public sealed record Fanned(Work First, Work Second) : Event;

public sealed class FannedFirst(IServiceProvider services) : IEventHandler<Fanned>
{
    public Task<Outcome> HandleAsync(Fanned message, IMessageContext context, CancellationToken cancellationToken)
        => message.First(services, cancellationToken);
}

public sealed class FannedSecond(IServiceProvider services) : IEventHandler<Fanned>
{
    public Task<Outcome> HandleAsync(Fanned message, IMessageContext context, CancellationToken cancellationToken)
        => message.Second(services, cancellationToken);
}

/// <summary>A sequential event whose two handlers each run in their own <c>RequiresNew</c> transaction.</summary>
public sealed record Sequenced(Work First, Work Second) : Event;

[Transactional(TransactionPropagation.RequiresNew)]
public sealed class SequencedFirst(IServiceProvider services) : IEventHandler<Sequenced>
{
    public Task<Outcome> HandleAsync(Sequenced message, IMessageContext context, CancellationToken cancellationToken)
        => message.First(services, cancellationToken);
}

[Transactional(TransactionPropagation.RequiresNew)]
public sealed class SequencedSecond(IServiceProvider services) : IEventHandler<Sequenced>
{
    public Task<Outcome> HandleAsync(Sequenced message, IMessageContext context, CancellationToken cancellationToken)
        => message.Second(services, cancellationToken);
}

public static class Probes
{
    public static Probe For(TransactionPropagation propagation, bool retry, Work body) => (propagation, retry) switch
    {
        (TransactionPropagation.Required, false) => new RequiredProbe(body),
        (TransactionPropagation.Required, true) => new RequiredRetryProbe(body),
        (TransactionPropagation.Supports, false) => new SupportsProbe(body),
        (TransactionPropagation.Supports, true) => new SupportsRetryProbe(body),
        (TransactionPropagation.RequiresNew, false) => new RequiresNewProbe(body),
        (TransactionPropagation.RequiresNew, true) => new RequiresNewRetryProbe(body),
        (TransactionPropagation.Suppress, false) => new SuppressProbe(body),
        _ => new SuppressRetryProbe(body)
    };

    public static readonly Type[] Handlers =
    [
        typeof(ProbeHandler<DefaultProbe>), typeof(ProbeHandler<RequiredProbe>), typeof(ProbeHandler<RequiredRetryProbe>),
        typeof(ProbeHandler<SupportsProbe>), typeof(ProbeHandler<SupportsRetryProbe>), typeof(ProbeHandler<RequiresNewProbe>),
        typeof(ProbeHandler<RequiresNewRetryProbe>), typeof(ProbeHandler<SuppressProbe>), typeof(ProbeHandler<SuppressRetryProbe>),
        typeof(ProbeHandler<AttributedProbe>), typeof(ProbeHandler<ReadUncommittedProbe>), typeof(FannedFirst), typeof(FannedSecond),
        typeof(SequencedFirst), typeof(SequencedSecond)
    ];
}

/// <summary>Real EF Core transactions on a shared-cache in-memory SQLite database, Messaging and direct execution wired together.</summary>
public sealed class Harness : IAsyncDisposable
{
    private readonly SqliteConnection _keeper = new($"Data Source={Guid.NewGuid():N};Mode=Memory;Cache=Shared;Pooling=False;Default Timeout=1");
    private ServiceProvider? _provider;

    public Harness()
    {
        _keeper.Open();
        using (var db = new NotesDb(new DbContextOptionsBuilder<NotesDb>().UseSqlite(_keeper).Options))
        {
            db.Database.EnsureCreated();
        }

        Services.AddSingleton<ILogger<MessageHandlerAdapter>>(NullLogger<MessageHandlerAdapter>.Instance);
        Services.AddScoped<ScopeMarker>();
        Services.AddMessages();
        Services.AddCommands();
        Services.AddEvents(o => o.ForEvent<Fanned>(EventExecutionMode.Parallel));
        Services.Configure<MessageHandlerExtractorConfiguration>(o =>
        {
            foreach (var handler in Probes.Handlers)
            {
                o.Handlers.Add(handler);
            }
        });
    }

    public ServiceCollection Services { get; } = new();

    public RecordingObserver Observer { get; } = new();

    public ServiceProvider Start(
        Action<TransactionalOptions>? transactions = null,
        bool provider = true,
        IInterceptor? interceptor = null,
        string? storeKey = null,
        bool observe = true,
        Action<TransactionalMessagingOptions>? messaging = null)
    {
        if (observe)
        {
            Services.AddSingleton<IExecutionLifecycleObserver>(Observer);
        }

        Services.AddDbContext<NotesDb>(o =>
        {
            o.UseSqlite(_keeper.ConnectionString);
            o.AddInterceptors(new DeferredBegin());
            if (interceptor is not null)
            {
                o.AddInterceptors(interceptor);
            }
        });

        if (provider)
        {
            Services.AddEntityFrameworkTransactions<NotesDb>(storeKey);
        }

        Services.AddTransactionalExecution(o =>
        {
            o.Retry.BaseDelay = TimeSpan.Zero;
            o.Retry.UseJitter = false;
            transactions?.Invoke(o);
        });
        Services.AddTransactionalMessaging(messaging);
        return _provider = Services.BuildServiceProvider();
    }

    public string[] Notes()
    {
        using var command = _keeper.CreateCommand();
        command.CommandText = "SELECT Text FROM Notes ORDER BY Id";
        using var reader = command.ExecuteReader();
        var notes = new List<string>();
        while (reader.Read())
        {
            notes.Add(reader.GetString(0));
        }

        return [.. notes];
    }

    public async ValueTask DisposeAsync()
    {
        if (_provider is not null)
        {
            await _provider.DisposeAsync();
        }

        await _keeper.DisposeAsync();
    }

    /// <summary>Deferred BEGIN, so a nested isolated transaction can write while the outer one has not written yet.</summary>
    private sealed class DeferredBegin : DbTransactionInterceptor
    {
        public override ValueTask<InterceptionResult<DbTransaction>> TransactionStartingAsync(DbConnection connection,
            TransactionStartingEventData eventData, InterceptionResult<DbTransaction> result, CancellationToken cancellationToken = default)
            => new(InterceptionResult<DbTransaction>.SuppressWithResult(
                ((SqliteConnection)connection).BeginTransaction(eventData.IsolationLevel == IsolationLevel.Unspecified ? IsolationLevel.Serializable : eventData.IsolationLevel, deferred: true)));
    }
}

public static class WorkExtensions
{
    public static Outcome Ok => Unit.Default;

    public static ITransactionBoundary? Transaction(this IServiceProvider services)
        => services.GetRequiredService<ITransactionContext>().CurrentTransaction;

    public static Guid Marker(this IServiceProvider services) => services.GetRequiredService<ScopeMarker>().Id;

    public static void Write(this IServiceProvider services, string text)
        => services.GetRequiredService<NotesDb>().Notes.Add(new Note { Text = text });

    public static Task<Outcome> Dispatch(this IServiceProvider services, Command command, CancellationToken cancellationToken = default)
        => services.GetRequiredService<ICommandDispatcher>().DispatchAsync(command, cancellationToken);

    public static ITransactionalExecutor Executor(this IServiceProvider services) => services.GetRequiredService<ITransactionalExecutor>();
}

/// <summary>Records every lifecycle notification in order.</summary>
public sealed class RecordingObserver : IExecutionLifecycleObserver
{
    private readonly ConcurrentQueue<object> _events = new();

    public object[] Events => [.. _events];
    public TransactionCompleted[] Transactions => [.. _events.OfType<TransactionCompleted>()];
    public AttemptCompleted[] Attempts => [.. _events.OfType<AttemptCompleted>()];
    public OperationCompleted[] Operations => [.. _events.OfType<OperationCompleted>()];

    public ValueTask OnTransactionCompletedAsync(TransactionCompleted completed, CancellationToken cancellationToken)
    {
        _events.Enqueue(completed);
        return default;
    }

    public ValueTask OnAttemptCompletedAsync(AttemptCompleted completed, CancellationToken cancellationToken)
    {
        _events.Enqueue(completed);
        return default;
    }

    public ValueTask OnOperationCompletedAsync(OperationCompleted completed, CancellationToken cancellationToken)
    {
        _events.Enqueue(completed);
        return default;
    }

    public void Clear() => _events.Clear();
}
