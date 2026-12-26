using System.Data;
using System.Data.Common;
using FluentAssertions.LanguageExt;
using LanguageExt;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Commands;
using NEvo.Messaging.Events;
using NEvo.Messaging.Handling;
using NEvo.Messaging.Transactions;
using NEvo.Transactions;
using Outcome = LanguageExt.Either<System.Exception, LanguageExt.Unit>;

namespace NEvo.Messaging.EntityFramework.Tests;

/// <summary>What leaves a handler or a transaction when a real version check on SQLite finds another version.</summary>
public sealed partial class ConcurrencyConflictTests : IDisposable
{
    private readonly SqliteConnection _keeper = new($"Data Source={Guid.NewGuid():N};Mode=Memory;Cache=Shared;Pooling=False;Default Timeout=1");
    private readonly ServiceCollection _services = new();
    private ServiceProvider? _provider;
    private static readonly Outcome Success = Unit.Default;

    public ConcurrencyConflictTests()
    {
        _keeper.Open();
        using var db = Read();
        db.Database.EnsureCreated();
        db.Rooms.Add(new Room { Id = 1, Name = "free", Version = 1 });
        db.SaveChanges();
    }

    public void Dispose()
    {
        _provider?.Dispose();
        _keeper.Dispose();
    }

    private RoomsDb Read() => new(new DbContextOptionsBuilder<RoomsDb>().UseSqlite(_keeper).Options);

    private IServiceProvider Start(Action<TransactionalMessagingOptions>? configure = null, bool inbox = false)
    {
        Register(_services, configure, inbox);
        return _provider = _services.BuildServiceProvider();
    }

    private void Register(IServiceCollection _services, Action<TransactionalMessagingOptions>? configure, bool inbox = false)
    {
        _services.AddSingleton(_scenario);
        _services.AddSingleton<ILogger<MessageHandlerAdapter>>(NullLogger<MessageHandlerAdapter>.Instance);
        _services.AddMessages();
        _services.AddCommands();
        _services.AddEvents();
        _services.Configure<MessageHandlerExtractorConfiguration>(o =>
        {
            foreach (var type in new[] { typeof(ChangeHandler), typeof(FirstHandler), typeof(SecondHandler) })
                o.Handlers.Add(type);
        });
        _services.AddDbContext<RoomsDb>(o => o.UseSqlite(_keeper.ConnectionString).AddInterceptors(new DeferredBegin()));
        _services.AddEntityFrameworkMessageTransactions<RoomsDb>();
        _services.AddTransactionalMessaging(configure);
        if (inbox)
        {
            _services.AddEntityFrameworkInbox<RoomsDb>();
            _services.AddInbox();
        }
    }

    /// <summary>Changes the room as somebody who read an older version: saving it is a version conflict.</summary>
    private static void ChangeStale(RoomsDb db)
    {
        var room = new Room { Id = 1, Name = "free", Version = 0 };
        db.Attach(room);
        room.Name = "stale";
    }

    private static void ChangeCurrent(RoomsDb db)
    {
        var room = db.Rooms.Single();
        room.Name = "taken";
        room.Version++;
    }

    private static async Task<Outcome> SaveStale(RoomsDb db)
    {
        ChangeStale(db);
        await db.SaveChangesAsync();
        return Success;
    }

    private string RoomName()
    {
        using var read = Read();
        return read.Rooms.Single().Name;
    }

    private delegate Task<Outcome> Body(RoomsDb db, IServiceProvider services, IMessageContext context);

    private sealed record Change(Body Run) : Command;

    private sealed class ChangeHandler(RoomsDb db, IServiceProvider sp) : ICommandHandler<Change>
    {
        public Task<Outcome> HandleAsync(Change message, IMessageContext context, CancellationToken token)
            => message.Run(db, sp, context);
    }

    private static Task<Outcome> Dispatch(IServiceProvider sp, Body body)
        => sp.GetRequiredService<ICommandDispatcher>().DispatchAsync(new Change(body), default);

    private static void RetryConflicts(TransactionalMessagingOptions options)
    {
        options.DefaultRetryMode = TransactionRetryMode.Enabled;
        options.Retry.BaseDelay = TimeSpan.Zero;
        options.Retry.RetryOnConcurrencyConflict = true;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AConflictIsHandledOnceUnlessConflictRetryIsOn(bool retryEnabled)
    {
        // Transaction retry without the conflict option must not repeat a conflict either.
        await using var scope = Start(retryEnabled
            ? o =>
            {
                o.DefaultRetryMode = TransactionRetryMode.Enabled;
                o.Retry.BaseDelay = TimeSpan.Zero;
            }
        : null).CreateAsyncScope();
        var calls = 0;

        var result = await Dispatch(scope.ServiceProvider, (db, _, _) =>
        {
            calls++;
            return SaveStale(db);
        });

        result.Should().BeLeft().Which.GetBaseException().Should().BeOfType<DbUpdateConcurrencyException>();
        calls.Should().Be(1);
        RoomName().Should().Be("free");
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(int.MaxValue, false)]
    public async Task ConflictRetryRepeatsTheHandler(int conflicts, bool succeeds)
    {
        await using var scope = Start(RetryConflicts).CreateAsyncScope();
        var calls = 0;

        var result = await Dispatch(scope.ServiceProvider, async (db, _, _) =>
        {
            if (++calls <= conflicts)
                return await SaveStale(db);
            ChangeCurrent(db);
            return Success;
        });

        result.IsRight.Should().Be(succeeds);
        calls.Should().Be(succeeds ? 2 : 4);
        RoomName().Should().Be(succeeds ? "taken" : "free");
    }

    [Fact]
    public async Task ACatchOfTheEfExceptionInAHandlerRunsAndItsErrorIsTheResult()
    {
        await using var scope = Start().CreateAsyncScope();
        var replacement = new InvalidOperationException("The room was taken.");

        var result = await Dispatch(scope.ServiceProvider, async (db, _, _) =>
        {
            try
            {
                return await SaveStale(db);
            }
            catch (DbUpdateConcurrencyException)
            {
                return replacement;
            }
        });

        result.Should().BeLeft().Which.Should().BeSameAs(replacement);
    }

    private record Changed(Body First) : Event;
    private sealed record ChangedTwice(Body First, Body Second) : Event;

    private sealed class FirstHandler(RoomsDb db, IServiceProvider sp) : IEventHandler<Changed>, IEventHandler<ChangedTwice>
    {
        public Task<Outcome> HandleAsync(Changed message, IMessageContext context, CancellationToken token) => message.First(db, sp, context);
        public Task<Outcome> HandleAsync(ChangedTwice message, IMessageContext context, CancellationToken token) => message.First(db, sp, context);
    }

    private sealed class SecondHandler(RoomsDb db, IServiceProvider sp) : IEventHandler<ChangedTwice>
    {
        public Task<Outcome> HandleAsync(ChangedTwice message, IMessageContext context, CancellationToken token) => message.Second(db, sp, context);
    }

    private static Task<Outcome> Publish(IServiceProvider sp, Event message)
        => sp.GetRequiredService<IEventPublisher>().PublishAsync(message, default);

    /// <summary>A handler that loses a conflict: in its own save, or in the save NEvo does before the commit.</summary>
    private static Body Lose(bool saves) => (db, _, _) =>
    {
        if (saves)
            return SaveStale(db);
        ChangeStale(db);
        return Task.FromResult(Success);
    };

    private static ConcurrencyConflictException ShouldBeAConflict(Outcome result)
    {
        var error = result.Should().BeLeft().Which;
        var conflict = ConcurrencyConflictException.Find(error);
        conflict.Should().NotBeNull("the error is {0}", error);
        conflict!.InnerException.Should().BeOfType<DbUpdateConcurrencyException>();
        return conflict;
    }

    private int Orders()
    {
        using var read = Read();
        return read.Orders.Count();
    }

    private static void Write(RoomsDb db) => db.Orders.Add(new BusinessOrder { Id = Guid.NewGuid(), Name = "order" });

    // AC1, AC13
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ACommandThatLosesReturnsTheConflict(bool saves)
    {
        await using var scope = Start().CreateAsyncScope();

        var result = await Dispatch(scope.ServiceProvider, Lose(saves));

        result.Should().BeLeft().Which.Should().BeOfType<ConcurrencyConflictException>();
        ShouldBeAConflict(result);
        RoomName().Should().Be("free");
    }

    // AC2, AC11
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task APublisherGetsTheConflictInAnAggregate_AndTheSameCommandSucceedsWhenRepeated(bool saves)
    {
        await using var provider = (ServiceProvider)Start();
        var attempts = 0;
        Body command = async (db, sp, _) =>
        {
            Write(db);
            await db.SaveChangesAsync();
            return await Publish(sp, new Changed((rooms, _, _) =>
            {
                if (++attempts == 1)
                    return Lose(saves)(rooms, sp, null!);
                ChangeCurrent(rooms);
                return Task.FromResult(Success);
            }));
        };

        await using (var scope = provider.CreateAsyncScope())
        {
            var result = await Dispatch(scope.ServiceProvider, command);

            // A handler that does not save joins the transaction: its changes are saved before the commit of the command.
            if (saves)
                result.Should().BeLeft().Which.Should().BeOfType<AggregateException>();
            ShouldBeAConflict(result);
            Orders().Should().Be(0);
        }

        await using var repeat = provider.CreateAsyncScope();
        // A repeated request starts a new root pipeline, without the message context of the first one.
        Task<Outcome> again;
        using (ExecutionContext.SuppressFlow())
            again = Task.Run(() => Dispatch(repeat.ServiceProvider, command));
        (await again).Should().BeRight();
        Orders().Should().Be(1);
        RoomName().Should().Be("taken");
    }

    // AC3
    [Fact]
    public async Task AConflictOfANestedEventReachesTheFirstPublisher()
    {
        await using var scope = Start().CreateAsyncScope();

        var result = await Dispatch(scope.ServiceProvider, (_, sp, _) =>
            Publish(sp, new Changed((_, inner, _) => Publish(inner, new Changed(Lose(saves: true))))));

        ShouldBeAConflict(result);
    }

    // AC4
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AConflictOfAHandlerInItsOwnTransactionReachesThePublisher(bool saves)
    {
        await using var scope = Start(o => o.ForHandler<FirstHandler>(TransactionPropagation.RequiresNew)).CreateAsyncScope();

        var result = await Dispatch(scope.ServiceProvider, (_, sp, _) => Publish(sp, new Changed(Lose(saves))));

        result.Should().BeLeft().Which.Should().BeOfType<AggregateException>().Which.InnerExceptions
            .Should().ContainSingle().Which.Should().BeOfType<IsolatedHandlerException>();
        ShouldBeAConflict(result);
    }

    // AC5
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TwoFailingHandlersAreNotOneConflict(bool twoConflicts)
    {
        await using var scope = Start(o =>
        {
            o.ForHandler<FirstHandler>(TransactionPropagation.RequiresNew);
            o.ForHandler<SecondHandler>(TransactionPropagation.RequiresNew);
        }).CreateAsyncScope();
        Body other = (_, _, _) => Task.FromResult<Outcome>(new InvalidOperationException("other"));

        var result = await Dispatch(scope.ServiceProvider, (_, sp, _) =>
            Publish(sp, new ChangedTwice(Lose(saves: true), twoConflicts ? Lose(saves: true) : other)));

        var error = result.Should().BeLeft().Which;
        error.Should().BeOfType<AggregateException>().Which.InnerExceptions.Should().HaveCount(2);
        ConcurrencyConflictException.Find(error).Should().BeNull();
    }

    // AC15, also for a failed checkpoint before a nested message
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnIgnoredConflictAbortsTheTransactionWithTheConflictAsItsCause(bool checkpoint)
    {
        await using var scope = Start().CreateAsyncScope();

        var result = await Dispatch(scope.ServiceProvider, async (db, sp, _) =>
        {
            Write(db);
            await db.SaveChangesAsync();
            if (checkpoint)
            {
                ChangeStale(db);
                (await Dispatch(sp, (_, _, _) => throw new InvalidOperationException("Checkpoint was skipped"))).Should().BeLeft();
            }
            else
            {
                (await Publish(sp, new Changed(Lose(saves: true)))).Should().BeLeft();
            }

            return Success;
        });

        var aborted = result.Should().BeLeft().Which.Should().BeOfType<TransactionAbortedException>().Which;
        aborted.InnerException.Should().BeSameAs(ShouldBeAConflict(result));
        Orders().Should().Be(0);
        RoomName().Should().Be("free");
    }

    [Fact]
    public async Task AFailedCheckpointBeforeANestedMessageReturnsTheConflict()
    {
        await using var scope = Start().CreateAsyncScope();

        var result = await Dispatch(scope.ServiceProvider, (db, sp, _) =>
        {
            ChangeStale(db);
            return Dispatch(sp, (_, _, _) => throw new InvalidOperationException("Checkpoint was skipped"));
        });

        result.Should().BeLeft().Which.Should().BeOfType<ConcurrencyConflictException>();
        ShouldBeAConflict(result);
    }

    [Fact]
    public async Task AConflictInTheSaveOfTheInboxBeforeItRegistersTheMessageIsTranslated()
    {
        await using var scope = Start(inbox: true).CreateAsyncScope();

        var result = await Dispatch(scope.ServiceProvider, Lose(saves: false));

        result.Should().BeLeft().Which.Should().BeOfType<ConcurrencyConflictException>();
        ShouldBeAConflict(result);
        using var read = Read();
        read.InboxProcessedMessages.Should().BeEmpty();
    }

    [Fact]
    public async Task AConflictWithoutATransactionIsTranslated()
    {
        await using var scope = Start(o => o.ForMessage<Change>(TransactionPropagation.Suppress)).CreateAsyncScope();

        var result = await Dispatch(scope.ServiceProvider, (db, _, _) =>
        {
            db.Database.CurrentTransaction.Should().BeNull();
            return SaveStale(db);
        });

        ShouldBeAConflict(result);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AConflictInDirectExecutionIsTranslated(bool saves)
    {
        await using var scope = Start().CreateAsyncScope();
        var services = scope.ServiceProvider;

        var result = await services.GetRequiredService<ITransactionalExecutor>()
            .ExecuteAsync(_ => Lose(saves)(services.GetRequiredService<RoomsDb>(), services, null!));

        result.Should().BeLeft().Which.Should().BeOfType<ConcurrencyConflictException>();
        ShouldBeAConflict(result);
    }

    [Fact]
    public async Task AnEfConflictInsideAnotherExceptionIsUnchanged()
    {
        await using var scope = Start().CreateAsyncScope();
        Exception? wrapper = null;

        var result = await Dispatch(scope.ServiceProvider, async (db, _, _) =>
        {
            try
            {
                return await SaveStale(db);
            }
            catch (DbUpdateConcurrencyException exception)
            {
                return wrapper = new InvalidOperationException("own", exception);
            }
        });

        result.Should().BeLeft().Which.Should().BeSameAs(wrapper);
        ConcurrencyConflictException.Find(wrapper).Should().BeNull();
    }

    [Fact]
    public async Task AnAggregateWithoutAConflictIsTheSameInstance()
    {
        await using var scope = Start().CreateAsyncScope();
        var aggregate = new AggregateException(new InvalidOperationException("one"), new TimeoutException());

        var result = await Dispatch(scope.ServiceProvider, (_, _, _) => Task.FromResult<Outcome>(aggregate));

        result.Should().BeLeft().Which.Should().BeSameAs(aggregate);
    }

    private sealed class Room
    {
        public int Id { get; set; }
        public string Name { get; set; } = "";
        public int Version { get; set; }
    }

    private sealed class RoomsDb(DbContextOptions<RoomsDb> options) : OrdersMessagingDbContext((DbContextOptions)options)
    {
        public DbSet<Room> Rooms => Set<Room>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);
            modelBuilder.Entity<Room>().Property(room => room.Version).IsConcurrencyToken();
        }
    }

    /// <summary>Deferred BEGIN, so a handler in its own transaction can write while the outer one has not written yet.</summary>
    private sealed class DeferredBegin : DbTransactionInterceptor
    {
        public override ValueTask<InterceptionResult<DbTransaction>> TransactionStartingAsync(DbConnection connection,
            TransactionStartingEventData data, InterceptionResult<DbTransaction> result, CancellationToken token = default)
            => new(InterceptionResult<DbTransaction>.SuppressWithResult(
                ((SqliteConnection)connection).BeginTransaction(IsolationLevel.Serializable, deferred: true)));
    }
}
