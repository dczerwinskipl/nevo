using System.Collections.Concurrent;
using System.Diagnostics;
using LanguageExt;
using Microsoft.Data.SqlClient;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NEvo.Iam.Tests;
using NEvo.Messaging.Context;
using NEvo.Messaging.EntityFramework.Models;
using NEvo.Messaging.Outbox;
using NEvo.Messaging.Transporting;
using Status = NEvo.Messaging.EntityFramework.Models.OutboxMessage.OutboxMessageStatus;

namespace NEvo.Messaging.EntityFramework.Tests;

/// <summary>
/// The worker of the outbox delivery in a started host, with a transport of the test. The payload of an event says how the
/// receiver answers it: <c>answer:key/number</c>.
/// </summary>
public sealed class OutboxDeliveryWorkerTests
{
    private const string A = "availability";
    private const string B = "rooms";

    [Fact]
    public Task BadEventsDoNotStopHealthyOnes_OnSqlite() => OnSqlite(BadEventsDoNotStopHealthyOnes);

    [SqlServerFact]
    [Trait("Category", "SqlServer")]
    public Task BadEventsDoNotStopHealthyOnes_OnSqlServer() => OnSqlServer(BadEventsDoNotStopHealthyOnes);

    private static async Task BadEventsDoNotStopHealthyOnes(Action<DbContextOptionsBuilder> database)
    {
        // One for every group of answers, and several that are not reached at once, so that the receiver gets paused.
        string[] notAccepted = ["notAccepted", "refused", "throws"];
        string[] deferred = ["notReached1", "notReached2", "notReached3", "notReached4", "unavailable"];
        var bad = deferred.Concat(notAccepted).ToList();
        const int keys = 8, eventsPerKey = 5;

        var network = new Network();
        await using var app = await App.CreateAsync(database, network, [A], o => o.MaxAttempts = 3);
        foreach (var answer in bad)
        {
            await app.SaveAsync($"{answer}:{answer}/1", answer, A);
            await app.SaveAsync($"ok:{answer}/2", answer, A);
        }
        for (var i = 1; i <= eventsPerKey; i++)
        {
            for (var key = 0; key < keys; key++)
                await app.SaveAsync($"ok:healthy-{key}/{i}", $"healthy-{key}", A);
        }

        await app.StartAsync();

        await Eventually(async () =>
        {
            var current = await app.RowsAsync();
            return network.Arrived.Count == keys * eventsPerKey
                && current.Count(r => r.Status == Status.Failed) == notAccepted.Length
                && deferred.All(answer => current.Single(r => r.Payload.StartsWith(answer + ":")).Deferrals > 0);
        });
        InOrderPerKey(network.Arrived).Should().BeTrue();
        network.Arrived.Should().OnlyContain(a => a.Payload.StartsWith("ok:healthy-"), "the events behind a bad one wait");

        var rows = await app.RowsAsync();
        rows.Where(r => r.Status == Status.Failed).Should().OnlyContain(r => r.Attempts == 3 && r.LastError != null && r.Deferrals == 0);
        foreach (var answer in deferred)
        {
            var row = rows.Single(r => r.Payload.StartsWith(answer + ":"));
            (row.Status, row.Attempts).Should().Be((Status.Created, 0), answer);
            row.Deferrals.Should().BePositive(answer);
            row.LastError.Should().Contain(nameof(MessageReceiverUnavailableException));
        }

        // The operator gives up an event that waits and one that is set aside, both while the receiver still does not accept them.
        foreach (var row in rows.Where(r => r.Payload.StartsWith("notReached1:") || r.Payload.StartsWith("refused:")))
            await Eventually(() => app.StoreAsync(s => s.DiscardAsync(row.MessageId, A)));

        // After the receiver is repaired, the waiting events arrive by themselves; the set-aside ones need the operator.
        network.Repaired = true;
        foreach (var row in rows.Where(r => r.Status == Status.Failed && !r.Payload.StartsWith("refused:")))
            (await app.StoreAsync(s => s.RetryAsync(row.MessageId, A))).Should().BeTrue();

        await Eventually(() => Task.FromResult(network.Arrived.Count == keys * eventsPerKey + 2 * bad.Count - 2));
        InOrderPerKey(network.Arrived).Should().BeTrue();
    }

    [SqlServerFact]
    [Trait("Category", "SqlServer")]
    public async Task AStoppedWorkerReleasesItsRows_AndTheOtherOneDeliversThem_OnSqlServer()
    {
        const int keys = 6, eventsPerKey = 5;
        await using var database = await SqlServerDatabase.CreateAsync(readCommittedSnapshot: true);
        void Database(DbContextOptionsBuilder o) => o.UseSqlServer(database.ConnectionString);

        var arrived = new ConcurrentQueue<Sent>();
        var stuck = new Network(arrived) { Behaviour = (_, token) => Task.Delay(Timeout.Infinite, token) };
        var healthy = new Network(arrived);
        // With the default lease of 30 seconds, only a release makes the rows free within this test.
        await using var first = await App.CreateAsync(Database, stuck, [A], o => o.BatchSize = 4);
        await using var second = await App.CreateAsync(Database, healthy, [A], createTables: false);
        for (var i = 1; i <= eventsPerKey; i++)
        {
            for (var key = 0; key < keys; key++)
                await first.SaveAsync($"ok:{key}/{i}", $"key-{key}", A);
        }

        await first.StartAsync();
        await Eventually(() => Task.FromResult(!stuck.Calls.IsEmpty));
        await second.StartAsync();
        await Eventually(() => Task.FromResult(arrived.Count >= (keys - 4) * eventsPerKey));

        var watch = Stopwatch.StartNew();
        await first.StopAsync();
        await Eventually(() => Task.FromResult(arrived.Count == keys * eventsPerKey));

        watch.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(20));
        InOrderPerKey(arrived).Should().BeTrue();
        arrived.Select(a => a.Payload).Should().OnlyHaveUniqueItems();
        await AllStored(second);
        (await second.RowsAsync()).Should().OnlyContain(r => r.Status == Status.Published && r.Attempts == 0 && r.Deferrals == 0);
    }

    [Fact]
    public async Task AReceiverThatIsDown_GetsFewCalls_AndEverythingOnceItIsBack()
    {
        var pause = TimeSpan.FromMilliseconds(200);
        var network = new Network { Down = true };
        await using var app = await App.CreateSqliteAsync(network, [A], o => o.MaxPause = pause);
        for (var i = 1; i <= 30; i++)
            await app.SaveAsync($"ok:{i % 5}/{i}", $"key-{i % 5}", A);
        for (var i = 1; i <= 10; i++)
            await app.SaveAsync($"ok:free-{i}/1", null, A);

        var watch = Stopwatch.StartNew();
        await app.StartAsync();
        await Eventually(() => Task.FromResult(network.Calls.Count >= 8));

        // Three calls before the first pause, then one after each.
        watch.Elapsed.Should().BeGreaterThan(pause * 4);

        network.Down = false;
        await Eventually(() => Task.FromResult(network.Arrived.Count == 40));
        InOrderPerKey(network.Arrived).Should().BeTrue();
        await AllStored(app);
        (await app.RowsAsync()).Should().OnlyContain(r => r.Status == Status.Published && r.Attempts == 0);
    }

    [Fact]
    public async Task ASlowReceiverDoesNotDelayAnotherOne()
    {
        var release = new TaskCompletionSource();
        var network = new Network();
        network.Behaviour = (sent, token) => sent.Receiver == A ? release.Task.WaitAsync(token) : Task.CompletedTask;
        await using var app = await App.CreateSqliteAsync(network, [A, B]);
        for (var i = 1; i <= 10; i++)
            await app.SaveAsync($"ok:k/{i}", "k", A, B);

        await app.StartAsync();
        await Eventually(() => Task.FromResult(network.Arrived.Count(a => a.Receiver == B) == 10));

        network.Arrived.Should().NotContain(a => a.Receiver == A);
        release.SetResult();
        await Eventually(() => Task.FromResult(network.Arrived.Count == 20));
    }

    [Fact]
    public async Task ACallThatOutlivesItsLease_IsCancelled_AndTheEventIsDeferred()
    {
        var cancelled = 0;
        var network = new Network
        {
            Behaviour = async (_, token) =>
            {
                try
                {
                    await Task.Delay(Timeout.Infinite, token);
                }
                catch (OperationCanceledException)
                {
                    Interlocked.Increment(ref cancelled);
                    throw;
                }
            }
        };
        await using var app = await App.CreateSqliteAsync(network, [A], o =>
        {
            o.LeaseDuration = TimeSpan.FromMilliseconds(200);
            o.MaxAttempts = 1;
        });
        await app.SaveAsync("ok:k/1", "k", A);

        await app.StartAsync();

        await Eventually(async () => (await app.RowsAsync()).Single().Deferrals >= 2);
        var row = (await app.RowsAsync()).Single();
        (row.Status, row.Attempts).Should().Be((Status.Created, 0));
        cancelled.Should().BeGreaterThanOrEqualTo(2);
    }

    [Fact]
    public async Task EveryMessageHasItsOwnScopeAndMessageContext()
    {
        var network = new Network();
        await using var app = await App.CreateSqliteAsync(network, [A]);
        for (var i = 1; i <= 3; i++)
            await app.SaveAsync($"ok:k/{i}", "k", A);

        await app.StartAsync();
        await Eventually(() => Task.FromResult(network.Arrived.Count == 3));

        network.Calls.Should().OnlyContain(c => c.HeaderOfContext == c.Payload);
        network.Calls.Select(c => c.Scope).Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public async Task UndeliveredEventsAreDelivered_AfterARestart()
    {
        using var file = new SqliteFile();
        var network = new Network { Down = true };
        await using (var before = await App.CreateAsync(file.Use, network, [A]))
        {
            for (var i = 1; i <= 5; i++)
                await before.SaveAsync($"ok:k/{i}", "k", A);
            await before.StartAsync();
            await Eventually(() => Task.FromResult(!network.Calls.IsEmpty));
            await before.StopAsync();
        }

        network.Down = false;
        await using var after = await App.CreateAsync(file.Use, network, [A], createTables: false);
        await after.StartAsync();

        await Eventually(() => Task.FromResult(network.Arrived.Count == 5));
        InOrderPerKey(network.Arrived).Should().BeTrue();
    }

    [Fact]
    public Task ATableThatIsMissingAtFirst_IsLogged_AndTheWorkerGoesOn_OnSqlite() => OnSqlite(TableMissingAtFirst);

    [SqlServerFact]
    [Trait("Category", "SqlServer")]
    public Task ATableThatIsMissingAtFirst_IsLogged_AndTheWorkerGoesOn_OnSqlServer() => OnSqlServer(TableMissingAtFirst);

    private static async Task TableMissingAtFirst(Action<DbContextOptionsBuilder> database)
    {
        var network = new Network();
        await using var app = await App.CreateAsync(database, network, [A], createTables: false);

        await app.StartAsync();
        await Eventually(() => Task.FromResult(app.Logs.Count(l => l.Level == LogLevel.Error && l.Message.Contains("goes on in")) >= 2));

        await app.CreateTablesAsync();
        await app.SaveAsync("ok:k/1", "k", A);

        await Eventually(() => Task.FromResult(network.Arrived.Count == 1));
    }

    [SqlServerFact]
    [Trait("Category", "SqlServer")]
    public async Task ADatabaseThatGoesAwayAndComesBack_OnSqlServer()
    {
        await using var database = await SqlServerDatabase.CreateAsync(readCommittedSnapshot: true);
        var network = new Network();
        await using var app = await App.CreateAsync(o => o.UseSqlServer(database.ConnectionString), network, [A]);
        await app.SaveAsync("ok:k/1", "k", A);
        await app.StartAsync();
        await Eventually(() => Task.FromResult(network.Arrived.Count == 1));

        var builder = new SqlConnectionStringBuilder(database.ConnectionString);
        var name = builder.InitialCatalog;
        builder.InitialCatalog = "master";
        builder.Pooling = false;
        await using var master = new SqlConnection(builder.ConnectionString);
        await master.OpenAsync();
        async Task ExecuteAsync(string sql)
        {
            await using var command = master.CreateCommand();
            command.CommandText = sql;
            await command.ExecuteNonQueryAsync();
        }

        await ExecuteAsync($"ALTER DATABASE [{name}] SET OFFLINE WITH ROLLBACK IMMEDIATE");
        try
        {
            await Eventually(() => Task.FromResult(app.Logs.Count(l => l.Level == LogLevel.Error && l.Message.Contains("goes on in")) >= 2));
        }
        finally
        {
            await ExecuteAsync($"ALTER DATABASE [{name}] SET ONLINE");
        }

        SqlConnection.ClearAllPools();
        await app.SaveAsync("ok:k/2", "k", A);
        await Eventually(() => Task.FromResult(network.Arrived.Count == 2));
    }

    [Fact]
    public async Task WaitingRowsWithoutATransport_AreLoggedAsAWarning()
    {
        var network = new Network();
        await using var app = await App.CreateSqliteAsync(network, [A]);
        await app.SaveAsync("ok:k/1", "k", "gone");
        await app.SaveAsync("ok:k/2", "k", "gone");
        // The rows of an application that delivers by itself.
        await app.SaveAsync("ok:k/3", "k", "");

        await app.StartAsync();

        await Eventually(() => Task.FromResult(app.Logs.Any(l => l.Level == LogLevel.Warning && l.Message.Contains("no IOutboxTransport"))));
        app.Logs.Where(l => l.Message.Contains("no IOutboxTransport")).Should().ContainSingle()
            .Which.Message.Should().StartWith("2 outbox rows wait for the receiver 'gone'");
    }

    [Theory]
    [InlineData(new string[0], "which has no IOutboxTransport")]
    [InlineData(new[] { B }, "which has no IOutboxTransport")]
    [InlineData(new[] { A, A }, "has more than one IOutboxTransport")]
    public async Task TheHostDoesNotStart_WhenARouteHasNotExactlyOneTransport(string[] transports, string expected)
    {
        using var file = new SqliteFile();
        await using var app = await App.CreateAsync(file.Use, new Network(), transports, o => o.Route(typeof(Routed), A));

        var start = () => app.StartAsync();

        (await start.Should().ThrowAsync<OptionsValidationException>()).Which.Message.Should().Contain(expected).And.Contain(A);
    }

    private sealed record Routed;

    private static async Task OnSqlite(Func<Action<DbContextOptionsBuilder>, Task> test)
    {
        using var file = new SqliteFile();
        await test(file.Use);
    }

    private static async Task OnSqlServer(Func<Action<DbContextOptionsBuilder>, Task> test)
    {
        await using var database = await SqlServerDatabase.CreateAsync(readCommittedSnapshot: true);
        await test(o => o.UseSqlServer(database.ConnectionString));
    }

    private static async Task Eventually(Func<Task<bool>> condition)
    {
        var watch = Stopwatch.StartNew();
        while (!await condition())
        {
            watch.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(60), "the condition has to be met");
            await Task.Delay(10);
        }
    }

    /// <summary>
    /// The worker stores that an event is published only after the transport has returned, so the rows follow the arrivals.
    /// </summary>
    private static Task AllStored(App app) =>
        Eventually(async () => (await app.RowsAsync()).All(r => r.Status == Status.Published));

    private static bool InOrderPerKey(IEnumerable<Sent> arrived) =>
        arrived.Where(a => a.Key is not null)
            .GroupBy(a => (a.Receiver, a.Key))
            .All(group =>
            {
                var numbers = group.Select(a => int.Parse(a.Payload.Split('/')[1])).ToList();
                return numbers.SequenceEqual(numbers.Order());
            });

    private sealed record Sent(string Receiver, string Payload, string? Key, string? HeaderOfContext, Guid Scope);

    /// <summary>A scoped service, to tell the scopes apart.</summary>
    private sealed class ScopeMarker
    {
        public Guid Id { get; } = Guid.NewGuid();
    }

    /// <summary>What the receivers do, shared by the transports of one or more hosts.</summary>
    private sealed class Network(ConcurrentQueue<Sent>? arrived = null)
    {
        private volatile bool _down;
        private volatile bool _repaired;

        public bool Down { get => _down; set => _down = value; }

        public bool Repaired { get => _repaired; set => _repaired = value; }

        public Func<Sent, CancellationToken, Task>? Behaviour { get; set; }

        public ConcurrentQueue<Sent> Calls { get; } = new();

        public ConcurrentQueue<Sent> Arrived { get; } = arrived ?? new();

        public async Task<Either<Exception, Unit>> SendAsync(Sent sent, CancellationToken cancellationToken)
        {
            Calls.Enqueue(sent);
            if (Down)
                return Unavailable(sent, reached: false);

            if (Behaviour is not null)
                await Behaviour(sent, cancellationToken);

            var answer = Repaired ? "ok" : sent.Payload.Split(':')[0];
            switch (answer)
            {
                case "ok":
                    Arrived.Enqueue(sent);
                    return Unit.Default;
                case "unavailable":
                    return Unavailable(sent, reached: true);
                case "notAccepted":
                    return new HttpRequestException("413");
                case "refused":
                    return new MessageRefusedException("no", "refused");
                case "throws":
                    throw new InvalidOperationException("thrown by the transport");
                default:
                    return Unavailable(sent, reached: false);
            }
        }

        private static MessageReceiverUnavailableException Unavailable(Sent sent, bool reached) =>
            new(sent.Receiver, reached, new HttpRequestException("no answer"));
    }

    private sealed class Transport(string receiver, Network network, IMessageContextAccessor accessor) : IOutboxTransport
    {
        public string Receiver => receiver;

        public Task<Either<Exception, Unit>> SendAsync(MessageEnvelopeDto message, CancellationToken cancellationToken)
        {
            // Fails with ObjectDisposedException when the context of an earlier message is still the current one.
            var context = accessor.MessageContext!;
            var scope = context.ServiceProvider.GetRequiredService<ScopeMarker>().Id;
            context.Headers.TryGetValue("payload", out var header);
            return network.SendAsync(new Sent(receiver, message.Payload, message.PartitionKey, header, scope), cancellationToken);
        }
    }

    private sealed class Logs : ILoggerProvider, ILogger
    {
        public ConcurrentQueue<(LogLevel Level, string Message)> Entries { get; } = new();

        public ILogger CreateLogger(string categoryName) => this;

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => Entries.Enqueue((logLevel, formatter(state, exception)));

        public void Dispose()
        {
        }
    }

    private sealed class SqliteFile : IDisposable
    {
        private readonly string _path = Path.Combine(Path.GetTempPath(), $"nevo_outbox_{Guid.NewGuid():N}.db");

        public void Use(DbContextOptionsBuilder options) => options.UseSqlite($"Data Source={_path}");

        public void Dispose()
        {
            SqliteConnection.ClearAllPools();
            File.Delete(_path);
        }
    }

    private sealed class App(IHost host, Logs logs, SqliteFile? file) : IAsyncDisposable
    {
        private bool _started;

        public IEnumerable<(LogLevel Level, string Message)> Logs => logs.Entries;

        public static async Task<App> CreateSqliteAsync(Network network, string[] receivers, Action<OutboxDeliveryOptions>? configure = null)
        {
            var file = new SqliteFile();
            return await CreateAsync(file.Use, network, receivers, configure, file: file);
        }

        public static async Task<App> CreateAsync(Action<DbContextOptionsBuilder> database, Network network, string[] receivers,
            Action<OutboxDeliveryOptions>? configure = null, bool createTables = true, SqliteFile? file = null)
        {
            var logs = new Logs();
            var builder = Host.CreateEmptyApplicationBuilder(null);
            builder.Logging.AddProvider(logs);
            builder.Services.AddMessages();
            builder.Services.AddDbContext<MessagingTestDbContext>(database);
            builder.Services.AddEntityFrameworkMessageTransactions<MessagingTestDbContext>();
            builder.Services.AddEntityFrameworkOutboxDelivery<MessagingTestDbContext>(o =>
            {
                // Short pauses: the first pause of a second is longer than the longest one.
                o.PollInterval = TimeSpan.FromMilliseconds(10);
                o.MaxPause = TimeSpan.FromMilliseconds(20);
                configure?.Invoke(o);
            });
            builder.Services.AddScoped<ScopeMarker>();
            foreach (var receiver in receivers)
            {
                builder.Services.AddScoped<IOutboxTransport>(sp => new Transport(receiver, network, sp.GetRequiredService<IMessageContextAccessor>()));
            }

            var app = new App(builder.Build(), logs, file);
            if (createTables)
                await app.CreateTablesAsync();
            return app;
        }

        public async Task StartAsync()
        {
            await host.StartAsync();
            _started = true;
        }

        public async Task StopAsync()
        {
            _started = false;
            await host.StopAsync();
        }

        /// <summary>Creates the database, or the tables in an existing one.</summary>
        public async Task CreateTablesAsync()
        {
            await using var scope = host.Services.CreateAsyncScope();
            var context = scope.ServiceProvider.GetRequiredService<MessagingTestDbContext>();
            if (!await context.Database.EnsureCreatedAsync())
                await context.Database.GetService<IRelationalDatabaseCreator>().CreateTablesAsync();
        }

        public async Task<T> StoreAsync<T>(Func<IOutboxDeliveryStore, Task<Either<Exception, T>>> call)
        {
            await using var scope = host.Services.CreateAsyncScope();
            return (await call(scope.ServiceProvider.GetRequiredService<IOutboxDeliveryStore>())).ExpectRight();
        }

        public Task SaveAsync(string payload, string? key, params string[] receivers) =>
            StoreAsync(s => s.SaveAsync(
                new MessageEnvelopeDto(Guid.NewGuid(), "type", payload, new MessageContextHeaders { ["payload"] = payload }, key), receivers));

        public async Task<List<OutboxMessage>> RowsAsync()
        {
            await using var scope = host.Services.CreateAsyncScope();
            return await scope.ServiceProvider.GetRequiredService<MessagingTestDbContext>().OutboxMessages.AsNoTracking().ToListAsync();
        }

        public async ValueTask DisposeAsync()
        {
            if (_started)
                await StopAsync();
            await ((IAsyncDisposable)host).DisposeAsync();
            file?.Dispose();
        }
    }
}
