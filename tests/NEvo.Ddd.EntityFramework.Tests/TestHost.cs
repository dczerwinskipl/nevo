using System.Data.Common;
using Microsoft.Data.SqlClient;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Hosting;
using NEvo.Messaging.Cqrs.Commands;
using NEvo.Messaging.Ddd;

namespace NEvo.Ddd.EntityFramework.Tests;

public enum Server
{
    Sqlite,
    SqlServer
}

internal sealed class SqlServerTheoryAttribute : TheoryAttribute
{
    public SqlServerTheoryAttribute() => Skip = SqlServerTestServer.SkipReason;
}

public sealed record HostSetup
{
    /// <summary>The ledger is its own store (and, on SQLite, its own database), so it can commit apart from the rooms.</summary>
    public bool SeparateLedgerStore { get; init; }

    public bool Messaging { get; init; } = true;
}

/// <summary>Rooms and ledgers in a new database, with the check on both contexts.</summary>
public sealed class CheckHost : IAsyncDisposable
{
    private readonly IHost _host;
    private readonly Func<ValueTask> _drop;

    private CheckHost(IHost host, Script script, Func<ValueTask> drop)
    {
        _host = host;
        Script = script;
        _drop = drop;
    }

    public Script Script { get; }

    public static async Task<CheckHost> StartAsync(Server server, HostSetup? setup = null)
    {
        setup ??= new HostSetup();
        var (main, ledger, use, drop) = await DatabasesAsync(server, setup.SeparateLedgerStore);
        var ledgerStore = setup.SeparateLedgerStore ? "ledger" : null;

        var builder = Host.CreateEmptyApplicationBuilder(null);
        var services = builder.Services;
        var script = new Script();
        services.AddLogging();
        services.AddSingleton(script);
        services.AddTransactionalExecution(o =>
        {
            o.Retry.BaseDelay = TimeSpan.FromMilliseconds(1);
            o.Retry.UseJitter = false;
        });
        services.AddEntityFrameworkSharedConnection(_ => main());
        if (setup.SeparateLedgerStore)
        {
            services.AddEntityFrameworkSharedConnection(_ => ledger(), ledgerStore);
        }

        services.AddTransactionalDbContext<RoomsDb>((_, connection, options) => use(options, connection));
        services.AddTransactionalDbContext<LedgerDb>((_, connection, options) => use(options, connection), ledgerStore);
        services.AddDomainEventCheck<RoomsDb>();
        services.AddDomainEventCheck<LedgerDb>();

        if (setup.Messaging)
        {
            services.AddMessages();
            services.AddCommands();
            services.AddTransactionalMessaging();
            services.AddDomainEvents();
            services.AddIntegrationEventMapper<Room, RoomMapper>();
            services.AddEntityFrameworkOutboxDelivery<RoomsDb>(o => o.Route(typeof(RoomRenamedIntegration), "billing"));
            services.AddScoped<NEvo.Messaging.Outbox.IOutboxTransport>(_ => new SilentTransport());
            services.Configure<MessageHandlerExtractorConfiguration>(o =>
            {
                o.Handlers.Add(typeof(RunHandler));
                o.Handlers.Add(typeof(RoomRenamedHandler));
            });
        }

        var host = builder.Build();
        await using (var scope = host.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<RoomsDb>().Database.EnsureCreatedAsync();
            var ledgers = scope.ServiceProvider.GetRequiredService<LedgerDb>().Database;
            if (!await ledgers.EnsureCreatedAsync())
            {
                await ledgers.GetService<IRelationalDatabaseCreator>().CreateTablesAsync();
            }
        }

        // The startup checks, without the background services of the outbox.
        host.Services.GetRequiredService<Microsoft.Extensions.Options.IStartupValidator>().Validate();
        return new CheckHost(host, script, drop);
    }

    private static async Task<(Func<DbConnection> Main, Func<DbConnection> Ledger, Action<DbContextOptionsBuilder, DbConnection> Use,
        Func<ValueTask> Drop)> DatabasesAsync(Server server, bool separateLedger)
    {
        static void Quiet(DbContextOptionsBuilder options)
            => options.ConfigureWarnings(w => w.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning));

        if (server == Server.SqlServer)
        {
            var database = await SqlServerDatabase.CreateAsync(readCommittedSnapshot: true);
            return (() => new SqlConnection(database.ConnectionString), () => new SqlConnection(database.ConnectionString),
                (options, connection) =>
                {
                    options.UseSqlServer(connection);
                    Quiet(options);
                },
                database.DisposeAsync);
        }

        var files = new List<string>();
        Func<DbConnection> File()
        {
            var path = Path.Combine(Path.GetTempPath(), $"nevo-ddd-{Guid.NewGuid():N}.db");
            files.Add(path);
            return () => new SqliteConnection($"Data Source={path};Default Timeout=5;Pooling=False");
        }

        var main = File();
        return (main, separateLedger ? File() : main,
            (options, connection) =>
            {
                options.UseSqlite(connection);
                Quiet(options);
            },
            () =>
            {
                files.ForEach(System.IO.File.Delete);
                return ValueTask.CompletedTask;
            });
    }

    public AsyncServiceScope Scope() => _host.Services.CreateAsyncScope();

    /// <summary>The work in its own scope and transaction, through the executor.</summary>
    public async Task<Either<Exception, Unit>> InTransaction(Func<IServiceProvider, Task> work)
    {
        await using var scope = Scope();
        return await InTransaction(scope.ServiceProvider, work);
    }

    public static Task<Either<Exception, Unit>> InTransaction(IServiceProvider services, Func<IServiceProvider, Task> work)
        => services.GetRequiredService<ITransactionalExecutor>().ExecuteAsync<IServiceProvider, Unit>(async (sp, _) =>
        {
            await work(sp);
            return Unit.Default;
        });

    public async Task<Either<Exception, Unit>> Command(Func<IServiceProvider, Task<Either<Exception, Unit>>> body)
    {
        await using var scope = Scope();
        return await scope.ServiceProvider.GetRequiredService<ICommandDispatcher>().DispatchAsync(new Run(body), default);
    }

    /// <summary>A room stored outside any transaction, so nothing checks it.</summary>
    public async Task<RoomId> Seed()
    {
        var id = RoomId.New();
        await using var scope = Scope();
        var db = scope.ServiceProvider.GetRequiredService<RoomsDb>();
        db.Add(new Room(id, "seeded"));
        await db.SaveChangesAsync();
        return id;
    }

    public async Task<T> Read<T>(Func<RoomsDb, Task<T>> read)
    {
        await using var scope = Scope();
        return await read(scope.ServiceProvider.GetRequiredService<RoomsDb>());
    }

    public Task<List<string>> RoomNames() => Read(db => db.Rooms.Select(r => r.Name).ToListAsync());

    public async Task<int> Ledgers()
    {
        await using var scope = Scope();
        return await scope.ServiceProvider.GetRequiredService<LedgerDb>().Ledgers.CountAsync();
    }

    public async ValueTask DisposeAsync()
    {
        await ((IAsyncDisposable)_host).DisposeAsync();
        SqliteConnection.ClearAllPools();
        await _drop();
    }

    private sealed class SilentTransport : NEvo.Messaging.Outbox.IOutboxTransport
    {
        public string Receiver => "billing";

        public Task<Either<Exception, Unit>> SendAsync(NEvo.Messaging.Transporting.MessageEnvelopeDto envelope, CancellationToken cancellationToken)
            => Task.FromResult<Either<Exception, Unit>>(Unit.Default);
    }
}

public static class TestExtensions
{
    public static RoomsDb Rooms(this IServiceProvider services) => services.GetRequiredService<RoomsDb>();

    public static LedgerDb LedgerContext(this IServiceProvider services) => services.GetRequiredService<LedgerDb>();

    public static IDomainEventDispatcher Dispatcher(this IServiceProvider services)
        => services.GetRequiredService<IDomainEventDispatcher>();

    public static Exception? Error(this Either<Exception, Unit> result)
        => result.MatchUnsafe(Right: _ => (Exception?)null, Left: error => error);
}
