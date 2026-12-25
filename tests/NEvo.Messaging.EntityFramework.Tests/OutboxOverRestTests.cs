using System.Collections.Concurrent;
using System.Data.Common;
using System.Diagnostics;
using LanguageExt;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Data.SqlClient;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NEvo.Iam.Tests;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Commands;
using NEvo.Messaging.EntityFramework.Models;
using NEvo.Messaging.Events;
using NEvo.Messaging.Handling;
using NEvo.Messaging.Web;
using NEvo.Web.Client;
using Status = NEvo.Messaging.EntityFramework.Models.OutboxMessage.OutboxMessageStatus;

namespace NEvo.Messaging.EntityFramework.Tests;

/// <summary>
/// The outbox, REST and the inbox together: hosts on ports, each with its own database, and no delivery code in the application.
/// </summary>
public sealed class OutboxOverRestTests
{
    public record RoomReserved(int Number) : Event;

    public record RoomReleased(int Number) : Event;

    /// <summary>The receiver answers as <paramref name="Answer"/> says.</summary>
    public record Answered(string Answer, string Padding = "") : Event;

    /// <summary>Goes to receivers that are broken on the way.</summary>
    public record Ping : Event;

    /// <summary>No host that only listens has a handler for it.</summary>
    public record Unheard : Event;

    public record HoldRoom(int Number) : Command;

    /// <summary>What the handlers of one host did.</summary>
    public sealed class Handled
    {
        public ConcurrentQueue<object> Messages { get; } = new();

        public int Count<T>() => Messages.OfType<T>().Count();

        public Task<Either<Exception, Unit>> Add(object message)
        {
            Messages.Enqueue(message);
            return Task.FromResult<Either<Exception, Unit>>(Unit.Default);
        }
    }

    public sealed class ReservedHandler(Handled handled) : IEventHandler<RoomReserved>
    {
        public Task<Either<Exception, Unit>> HandleAsync(RoomReserved message, IMessageContext context, CancellationToken cancellationToken)
            => handled.Add(message);
    }

    public sealed class ReleasedHandler(Handled handled) : IEventHandler<RoomReleased>
    {
        public Task<Either<Exception, Unit>> HandleAsync(RoomReleased message, IMessageContext context, CancellationToken cancellationToken)
            => handled.Add(message);
    }

    public sealed class AnsweredHandler(Handled handled) : IEventHandler<Answered>
    {
        public Task<Either<Exception, Unit>> HandleAsync(Answered message, IMessageContext context, CancellationToken cancellationToken)
            => message.Answer switch
            {
                "failed" => Left(new InvalidOperationException("failed")),
                "refused" => Left(new MessageRefusedException("room.not-available", "taken")),
                "not-found" => Left(new ResourceNotFoundException("gone")),
                "forbidden" => Left(new UnauthorizedAccessException("no")),
                "unavailable" => Left(new TimeoutException("the database is slow")),
                _ => handled.Add(message)
            };

        private static Task<Either<Exception, Unit>> Left(Exception error) => Task.FromResult<Either<Exception, Unit>>(error);
    }

    public sealed class HoldRoomHandler(Handled handled) : ICommandHandler<HoldRoom>
    {
        public Task<Either<Exception, Unit>> HandleAsync(HoldRoom message, IMessageContext context, CancellationToken cancellationToken)
            => handled.Add(message);
    }

    [Fact]
    public Task AnEventReachesItsHandlerHereAndEveryReceiver_OnSqlite() => ReachesEveryone(Database.Sqlite);

    [SqlServerFact]
    [Trait("Category", "SqlServer")]
    public Task AnEventReachesItsHandlerHereAndEveryReceiver_OnSqlServer() => ReachesEveryone(Database.SqlServer);

    // AC18
    private static async Task ReachesEveryone(Func<Task<Database>> database)
    {
        await using var availability = await Host.ReceiverAsync(database, typeof(ReservedHandler), typeof(ReleasedHandler));
        await using var rooms = await Host.ReceiverAsync(database, typeof(ReleasedHandler));
        await using var reservations = await Host.SenderAsync(database, services =>
        {
            services.AddRestEventReceiver(Client("availability", availability.Address), typeof(RoomReserved), typeof(RoomReleased));
            services.AddRestEventReceiver(Client("rooms", rooms.Address), typeof(RoomReleased));
        }, typeof(ReservedHandler));

        await reservations.PublishAsync(new RoomReserved(1));
        await reservations.PublishAsync(new RoomReleased(2));

        await Eventually(async () => (await reservations.RowsAsync()).All(r => r.Status == Status.Published));
        reservations.Handled.Count<RoomReserved>().Should().Be(1);
        availability.Handled.Count<RoomReserved>().Should().Be(1);
        availability.Handled.Count<RoomReleased>().Should().Be(1);
        rooms.Handled.Count<RoomReleased>().Should().Be(1);
        rooms.Handled.Count<RoomReserved>().Should().Be(0);
        (await reservations.RowsAsync()).Should().HaveCount(3);
    }

    [Fact]
    public Task AnEventThatIsDeliveredTwice_ChangesTheReceiverOnce_OnSqlite() => ChangesTheReceiverOnce(Database.Sqlite);

    [SqlServerFact]
    [Trait("Category", "SqlServer")]
    public Task AnEventThatIsDeliveredTwice_ChangesTheReceiverOnce_OnSqlServer() => ChangesTheReceiverOnce(Database.SqlServer);

    // AC13
    private static async Task ChangesTheReceiverOnce(Func<Task<Database>> database)
    {
        await using var availability = await Host.ReceiverAsync(database, typeof(ReservedHandler));
        var network = new LostAnswer();
        await using var reservations = await Host.SenderAsync(database, services =>
        {
            services.AddRestEventReceiver(Client("availability", availability.Address), typeof(RoomReserved));
            services.AddHttpClient("availability").AddHttpMessageHandler(() => new LosesTheFirstAnswer(network));
        });

        await reservations.PublishAsync(new RoomReserved(1));

        await Eventually(async () => (await reservations.RowsAsync()).Single().Status == Status.Published);
        network.Calls.Should().Be(2);
        (await reservations.RowsAsync()).Single().Deferrals.Should().Be(1);
        availability.Handled.Count<RoomReserved>().Should().Be(1);
    }

    [Fact]
    public async Task AnswersOfAReceiver_AreCountedOrDeferred()
    {
        string[] counted = ["failed", "refused", "not-found", "forbidden", "too-large"];
        await using var availability = await Host.ReceiverAsync(Database.Sqlite, [typeof(AnsweredHandler)],
            kestrel: o => o.Limits.MaxRequestBodySize = 16 * 1024);
        await using var reservations = await Host.SenderAsync(Database.Sqlite,
            services => services.AddRestEventReceiver(Client("availability", availability.Address), typeof(Answered)));

        foreach (var answer in counted.Where(a => a != "too-large").Append("unavailable").Append("ok"))
            await reservations.PublishAsync(new Answered(answer));
        await reservations.PublishAsync(new Answered("too-large", new string('x', 32 * 1024)));

        await Eventually(async () => (await reservations.RowsAsync()).All(r => r.Status != Status.Created || r.Deferrals > 0));
        var rows = await reservations.RowsAsync();

        foreach (var answer in counted)
        {
            var row = Of(rows, answer);
            (row.Status, row.Attempts, row.Deferrals).Should().Be((Status.Failed, 1, 0), answer);
        }

        Of(rows, "too-large").LastError.Should().Contain(nameof(HttpResponseException)).And.Contain("RequestEntityTooLarge");
        var unavailable = Of(rows, "unavailable");
        (unavailable.Status, unavailable.Attempts).Should().Be((Status.Created, 0));
        unavailable.LastError.Should().Contain(nameof(Outbox.MessageReceiverUnavailableException));
        Of(rows, "ok").Status.Should().Be(Status.Published);

        static OutboxMessage Of(List<OutboxMessage> rows, string answer) =>
            rows.Single(r => r.Payload.Contains($"\"Answer\":\"{answer}\"", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task AReceiverThatDoesNotAnswerAsOne_GetsTheEventDeferred()
    {
        await using var gateway = await Gateway.StartAsync();
        var receivers = new Dictionary<string, Action<HttpClientServiceConfiguration>>
        {
            // Nothing listens there.
            ["closed"] = Client("closed", new Uri("http://127.0.0.1:1/")),
            ["wrong-address"] = Client("wrong-address", new Uri(gateway.Address, "nothing-here/")),
            ["no-token"] = o =>
            {
                Client("no-token", new Uri(gateway.Address, "ok/"))(o);
                o.AuthenticationStrategy = new NoToken();
            },
            ["token-refused"] = Client("token-refused", new Uri(gateway.Address, "401/")),
            ["no-permission"] = Client("no-permission", new Uri(gateway.Address, "403/")),
            ["proxy"] = Client("proxy", new Uri(gateway.Address, "503/")),
            ["broken"] = Client("broken", new Uri(gateway.Address, "500/")),
            // A followed redirect would count the event as delivered.
            ["redirect"] = Client("redirect", new Uri(gateway.Address, "302/")),
            ["slow"] = Client("slow", new Uri(gateway.Address, "slow/"))
        };
        await using var reservations = await Host.SenderAsync(Database.Sqlite, services =>
        {
            foreach (var configure in receivers.Values)
                services.AddRestEventReceiver(configure, typeof(Ping));
            services.AddHttpClient("slow", client => client.Timeout = TimeSpan.FromMilliseconds(200));
        });

        await reservations.PublishAsync(new Ping());

        await Eventually(async () => (await reservations.RowsAsync()).All(r => r.Deferrals >= 2));
        var rows = await reservations.RowsAsync();
        rows.Select(r => r.Receiver).Should().BeEquivalentTo(receivers.Keys);
        rows.Should().OnlyContain(r => r.Status == Status.Created && r.Attempts == 0
            && r.LastError!.Contains(nameof(Outbox.MessageReceiverUnavailableException)));
    }

    [Fact]
    public async Task AReceiverWhoseDatabaseTimesOut_GetsTheEventDeferred_AndHandlesItLater()
    {
        var outage = new Outage();
        await using var availability = await Host.ReceiverAsync(
            async () => (await Database.Sqlite()).With(outage), typeof(ReservedHandler));
        await using var reservations = await Host.SenderAsync(Database.Sqlite,
            services => services.AddRestEventReceiver(Client("availability", availability.Address), typeof(RoomReserved)));
        outage.Down = true;

        await reservations.PublishAsync(new RoomReserved(1));

        // More often than the one attempt that is allowed.
        await Eventually(async () => (await reservations.RowsAsync()).Single() is { Deferrals: >= 2 } or { Status: Status.Failed });
        var row = (await reservations.RowsAsync()).Single();
        (row.Status, row.Attempts).Should().Be((Status.Created, 0), row.LastError);

        outage.Down = false;
        await Eventually(async () => (await reservations.RowsAsync()).Single().Status == Status.Published);
        availability.Handled.Count<RoomReserved>().Should().Be(1);
    }

    // SqlClient does not call this error transient, so the attempts count, as the API draft says for such a database.
    [SqlServerFact]
    [Trait("Category", "SqlServer")]
    public async Task AReceiverWhoseDatabaseIsOffline_GetsTheEventCounted_UntilAnOperatorRetries_OnSqlServer()
    {
        await using var availability = await Host.ReceiverAsync(Database.SqlServer, typeof(ReservedHandler));
        await using var reservations = await Host.SenderAsync(Database.Sqlite,
            services => services.AddRestEventReceiver(Client("availability", availability.Address), typeof(RoomReserved)));

        await availability.Database.SetOnlineAsync(false);
        try
        {
            await reservations.PublishAsync(new RoomReserved(1));

            await Eventually(async () => (await reservations.RowsAsync()).Single().Status == Status.Failed);
            var row = (await reservations.RowsAsync()).Single();
            (row.Attempts, row.Deferrals).Should().Be((1, 0));
        }
        finally
        {
            await availability.Database.SetOnlineAsync(true);
        }

        // The first tries can still fail: SqlClient repeats a failed login for some seconds.
        await Eventually(async () =>
        {
            var row = (await reservations.RowsAsync()).Single();
            if (row.Status == Status.Failed)
            {
                await using var scope = reservations.Services.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<Outbox.IOutboxDeliveryStore>().RetryAsync(row.MessageId, "availability");
            }

            return row.Status == Status.Published;
        });
        availability.Handled.Count<RoomReserved>().Should().Be(1);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnEventWithoutAHandler_IsSetAsideOnlyWhenTheReceiverRejectsIt(bool reject)
    {
        await using var availability = await Host.ReceiverAsync(Database.Sqlite, [], rejectEventsWithoutHandler: reject);
        await using var reservations = await Host.SenderAsync(Database.Sqlite,
            services => services.AddRestEventReceiver(Client("availability", availability.Address), typeof(Unheard)),
            maxAttempts: 2);

        await reservations.PublishAsync(new Unheard());

        await Eventually(async () => (await reservations.RowsAsync()).Single().Status != Status.Created);
        var row = (await reservations.RowsAsync()).Single();
        if (reject)
        {
            (row.Status, row.Attempts).Should().Be((Status.Failed, 2));
            row.LastError.Should().Contain(nameof(HttpResponseException));
        }
        else
        {
            (row.Status, row.Attempts).Should().Be((Status.Published, 0));
        }
    }

    // As the usage example of the API draft does.
    [Fact]
    public async Task OneReceiverName_ServesCommandsAndEvents()
    {
        await using var availability = await Host.ReceiverAsync(Database.Sqlite, typeof(ReservedHandler), typeof(HoldRoomHandler));
        await using var reservations = await Host.SenderAsync(Database.Sqlite, services =>
        {
            services.AddCommands();
            services.AddRestMessageDispatcher(Client("availability", availability.Address), typeof(HoldRoom));
            services.AddRestEventReceiver(Client("availability", availability.Address), typeof(RoomReserved));
        });

        using (var scope = reservations.Services.CreateScope())
        {
            (await scope.ServiceProvider.GetRequiredService<ICommandDispatcher>().DispatchAsync(new HoldRoom(1), CancellationToken.None))
                .ExpectRight();
        }

        await reservations.PublishAsync(new RoomReserved(1));

        await Eventually(() => Task.FromResult(availability.Handled.Count<RoomReserved>() == 1));
        availability.Handled.Count<HoldRoom>().Should().Be(1);
    }

    private static Action<HttpClientServiceConfiguration> Client(string name, Uri address) => o =>
    {
        o.Name = name;
        o.BaseAddress = address;
    };

    private static async Task Eventually(Func<Task<bool>> condition)
    {
        var watch = Stopwatch.StartNew();
        while (!await condition())
        {
            watch.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(60), "the condition has to be met");
            await Task.Delay(20);
        }
    }

    private static WebApplicationBuilder Builder()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        return builder;
    }

    private sealed class NoToken : IAuthenticationStrategy
    {
        public Task<Either<Exception, HttpClient>> AuthenticateHttpClientAsync(HttpClient client)
            => Task.FromResult<Either<Exception, HttpClient>>(new InvalidOperationException("Token was null or empty."));
    }

    private sealed class LostAnswer
    {
        private int _calls;

        public int Calls => _calls;

        public int Next() => Interlocked.Increment(ref _calls);
    }

    /// <summary>The receiver gets the first call and handles it, but its answer does not arrive.</summary>
    private sealed class LosesTheFirstAnswer(LostAnswer network) : DelegatingHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var response = await base.SendAsync(request, cancellationToken);
            if (network.Next() > 1)
                return response;

            response.EnsureSuccessStatusCode();
            response.Dispose();
            throw new HttpRequestException("The connection was lost.");
        }
    }

    /// <summary>While down, no connection of the database can be opened: it times out.</summary>
    private sealed class Outage : DbConnectionInterceptor
    {
        private volatile bool _down;

        public bool Down { get => _down; set => _down = value; }

        public override ValueTask<InterceptionResult> ConnectionOpeningAsync(DbConnection connection, ConnectionEventData eventData,
            InterceptionResult result, CancellationToken cancellationToken = default)
            => Down ? throw new TimeoutException("The database does not answer.") : ValueTask.FromResult(result);
    }

    /// <summary>What can stand at an address instead of a receiver.</summary>
    private sealed class Gateway(WebApplication app) : IAsyncDisposable
    {
        public Uri Address => new(app.Urls.First());

        public static async Task<Gateway> StartAsync()
        {
            var app = Builder().Build();
            app.MapPost("/ok/dispatch", () => Results.Ok());
            foreach (var status in new[] { 401, 403, 500, 503 })
                app.MapPost($"/{status}/dispatch", () => Results.StatusCode(status));
            app.MapPost("/302/dispatch", () => Results.Redirect("/ok/dispatch", preserveMethod: true));
            app.MapPost("/slow/dispatch", (CancellationToken aborted) => Task.Delay(TimeSpan.FromSeconds(30), aborted));
            await app.StartAsync();
            return new Gateway(app);
        }

        public ValueTask DisposeAsync() => app.DisposeAsync();
    }

    /// <summary>A new database of one host.</summary>
    private sealed class Database(Action<DbContextOptionsBuilder> use, Func<ValueTask> drop, string connectionString) : IAsyncDisposable
    {
        public Action<DbContextOptionsBuilder> Use => use;

        public Database With(IInterceptor interceptor) => new(options =>
        {
            use(options);
            options.AddInterceptors(interceptor);
        }, drop, connectionString);

        public static Task<Database> Sqlite()
        {
            var path = Path.Combine(Path.GetTempPath(), $"nevo_outbox_rest_{Guid.NewGuid():N}.db");
            var connectionString = $"Data Source={path}";
            return Task.FromResult(new Database(o => o.UseSqlite(connectionString), () =>
            {
                using (var connection = new SqliteConnection(connectionString))
                    SqliteConnection.ClearPool(connection);
                File.Delete(path);
                return ValueTask.CompletedTask;
            }, connectionString));
        }

        public static async Task<Database> SqlServer()
        {
            var database = await SqlServerDatabase.CreateAsync(readCommittedSnapshot: true);
            return new Database(o => o.UseSqlServer(database.ConnectionString), database.DisposeAsync, database.ConnectionString);
        }

        /// <summary>SQL Server only.</summary>
        public async Task SetOnlineAsync(bool online)
        {
            var builder = new SqlConnectionStringBuilder(connectionString);
            var name = builder.InitialCatalog;
            builder.InitialCatalog = "master";
            builder.Pooling = false;
            await using var master = new SqlConnection(builder.ConnectionString);
            await master.OpenAsync();
            await using var command = master.CreateCommand();
            command.CommandText = $"ALTER DATABASE [{name}] SET {(online ? "ONLINE" : "OFFLINE WITH ROLLBACK IMMEDIATE")}";
            await command.ExecuteNonQueryAsync();

            using var pooled = new SqlConnection(connectionString);
            SqlConnection.ClearPool(pooled);
        }

        public ValueTask DisposeAsync() => drop();
    }

    private sealed class Host(WebApplication app, Database database) : IAsyncDisposable
    {
        public Database Database => database;

        public IServiceProvider Services => app.Services;

        public Uri Address => new(app.Urls.First() + "/");

        public Handled Handled => app.Services.GetRequiredService<Handled>();

        /// <summary>A host that receives at <c>/dispatch</c>, with transactions and the inbox.</summary>
        public static Task<Host> ReceiverAsync(Func<Task<Database>> database, params Type[] handlers)
            => ReceiverAsync(database, handlers, kestrel: null);

        public static Task<Host> ReceiverAsync(Func<Task<Database>> database, Type[] handlers,
            Action<KestrelServerOptions>? kestrel = null, bool rejectEventsWithoutHandler = false)
            => StartAsync(database, handlers,
                services =>
                {
                    services.AddTransactionalMessaging();
                    services.AddEntityFrameworkInbox<MessagingTestDbContext>();
                    services.AddInbox();
                },
                kestrel,
                app => app.MapMessagesEndpoints(o => o.RejectEventsWithoutHandler = rejectEventsWithoutHandler, ""));

        /// <summary>A host that publishes through the outbox. An event is set aside after <paramref name="maxAttempts"/>.</summary>
        public static Task<Host> SenderAsync(Func<Task<Database>> database, Action<IServiceCollection> receivers, params Type[] handlers)
            => SenderAsync(database, receivers, 1, handlers);

        public static Task<Host> SenderAsync(Func<Task<Database>> database, Action<IServiceCollection> receivers, int maxAttempts,
            params Type[] handlers)
            => StartAsync(database, handlers, services =>
            {
                services.AddEntityFrameworkOutboxDelivery<MessagingTestDbContext>(o =>
                {
                    o.PollInterval = TimeSpan.FromMilliseconds(10);
                    o.MaxPause = TimeSpan.FromMilliseconds(20);
                    o.MaxAttempts = maxAttempts;
                });
                receivers(services);
            });

        private static async Task<Host> StartAsync(Func<Task<Database>> createDatabase, Type[] handlers,
            Action<IServiceCollection> configure, Action<KestrelServerOptions>? kestrel = null, Action<WebApplication>? map = null)
        {
            var database = await createDatabase();
            var builder = Builder();
            if (kestrel is not null)
                builder.WebHost.ConfigureKestrel(kestrel);
            var services = builder.Services;
            services.AddSingleton<Handled>();
            services.AddMessages();
            services.AddEvents();
            services.AddDbContext<MessagingTestDbContext>(database.Use);
            services.AddEntityFrameworkMessageTransactions<MessagingTestDbContext>();
            if (handlers.Contains(typeof(HoldRoomHandler)))
                services.AddCommands();
            foreach (var handler in handlers)
                services.AddScoped(handler);
            services.Configure<MessageHandlerExtractorConfiguration>(o =>
            {
                foreach (var handler in handlers)
                    o.Handlers.Add(handler);
            });
            configure(services);

            var app = builder.Build();
            await using (var scope = app.Services.CreateAsyncScope())
                await scope.ServiceProvider.GetRequiredService<MessagingTestDbContext>().Database.EnsureCreatedAsync();
            map?.Invoke(app);
            await app.StartAsync();
            return new Host(app, database);
        }

        public async Task PublishAsync(Event @event)
        {
            await using var scope = app.Services.CreateAsyncScope();
            (await scope.ServiceProvider.GetRequiredService<IEventPublisher>().PublishAsync(@event, CancellationToken.None)).ExpectRight();
        }

        public async Task<List<OutboxMessage>> RowsAsync()
        {
            await using var scope = app.Services.CreateAsyncScope();
            return await scope.ServiceProvider.GetRequiredService<MessagingTestDbContext>().OutboxMessages.AsNoTracking().ToListAsync();
        }

        public async ValueTask DisposeAsync()
        {
            await app.StopAsync();
            await app.DisposeAsync();
            await database.DisposeAsync();
        }
    }
}
