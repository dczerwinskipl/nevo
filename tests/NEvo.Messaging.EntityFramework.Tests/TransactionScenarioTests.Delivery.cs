using FluentAssertions.LanguageExt;
using Microsoft.Extensions.DependencyInjection;
using NEvo.Iam.Tests;
using NEvo.Messaging.Attributes;
using NEvo.Messaging.Context;
using NEvo.Messaging.EntityFramework.Models;
using NEvo.Messaging.Events;
using NEvo.Messaging.Handling;
using NEvo.Messaging.Outbox;
using NEvo.Messaging.Transactions;
using NEvo.Transactions;
using Outcome = LanguageExt.Either<System.Exception, LanguageExt.Unit>;

namespace NEvo.Messaging.EntityFramework.Tests;

/// <summary>The "Publishing" table of the outbox delivery, with the real registrations.</summary>
public sealed partial class TransactionScenarioTests
{
    private sealed record Shipped([property: PartitionKey(Type = "order")] int OrderId) : Event;

    [EventExecution(EventExecutionMode.Parallel)]
    private sealed record Announced(int OrderId) : Event;

    private sealed record Unrouted : Event;

    [PrivateMessage]
    private sealed record Noted : Event;

    private sealed class Local
    {
        public ActionInScope Run { get; set; } = (_, _, _) => Task.FromResult(Success);
        public int Calls;
    }

    private sealed class LocalHandler(Local local, OrdersMessagingDbContext db, IServiceProvider sp)
        : IEventHandler<Shipped>, IEventHandler<Announced>, IEventHandler<Noted>
    {
        public Task<Outcome> HandleAsync(Shipped e, IMessageContext c, CancellationToken token) => Handle(c);
        public Task<Outcome> HandleAsync(Announced e, IMessageContext c, CancellationToken token) => Handle(c);
        public Task<Outcome> HandleAsync(Noted e, IMessageContext c, CancellationToken token) => Handle(c);

        private Task<Outcome> Handle(IMessageContext context)
        {
            Interlocked.Increment(ref local.Calls);
            return local.Run(db, sp, context);
        }
    }

    private readonly Local _local = new();

    private IServiceProvider StartDelivery(bool handler = true, Action<TransactionalMessagingOptions>? configure = null)
    {
        _services.AddSingleton(_local);
        if (handler)
            _services.Configure<MessageHandlerExtractorConfiguration>(o => o.Handlers.Add(typeof(LocalHandler)));
        _services.AddEntityFrameworkOutboxDelivery<OrdersMessagingDbContext>(o => o
            .Route(typeof(Shipped), "billing", "stock")
            .Route(typeof(Announced), "billing"));
        // Deferred, so that a handler with its own transaction can write while the publisher has not written yet.
        return Start(configure, interceptor: new DeferredBegin());
    }

    private List<OutboxMessage> Rows()
    {
        using var read = Read();
        return read.OutboxMessages.AsNoTracking().OrderBy(m => m.Receiver).ToList();
    }

    private List<string> Orders()
    {
        using var read = Read();
        return read.Orders.Select(o => o.Name).OrderBy(n => n).ToList();
    }

    [Theory, Trait("SQLite limitations", Limits)]
    [InlineData("commit")]
    [InlineData("handler fails")]
    [InlineData("publisher fails")]
    public async Task RowsAreStoredFirst_AndShareTheOutcomeOfJoinedHandlers(string scenario)
    {
        await using var scope = StartDelivery().CreateAsyncScope();
        var rowsSeenByHandler = 0;
        _local.Run = (db, _, _) =>
        {
            rowsSeenByHandler = db.OutboxMessages.Count();
            Write(db, "handler");
            return Task.FromResult(scenario == "handler fails" ? Failure : Success);
        };

        var result = await Run(scope.ServiceProvider, async (db, sp, _) =>
        {
            Write(db, "publisher");
            var published = await Publish(sp, new Shipped(7));
            return scenario == "publisher fails" ? Failure : published;
        });

        _local.Calls.Should().Be(1);
        rowsSeenByHandler.Should().Be(2);
        if (scenario == "commit")
        {
            result.Should().BeRight();
            Orders().Should().Equal("handler", "publisher");
            var rows = Rows();
            rows.Select(r => r.Receiver).Should().Equal("billing", "stock");
            rows.Should().OnlyContain(r => r.PartitionKey == "order:7" && r.Status == OutboxMessage.OutboxMessageStatus.Created);
        }
        else
        {
            result.Should().BeLeft();
            Orders().Should().BeEmpty();
            Rows().Should().BeEmpty();
        }
    }

    [Theory, Trait("SQLite limitations", Limits)]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ParallelHandlersKeepTheirWork(bool publisherFails)
    {
        await using var scope = StartDelivery().CreateAsyncScope();
        _local.Run = async (db, _, _) =>
        {
            Write(db, "handler");
            await db.SaveChangesAsync();
            return Success;
        };

        var result = await Run(scope.ServiceProvider, async (db, sp, _) =>
        {
            var published = await Publish(sp, new Announced(7));
            published.Should().BeRight();
            Write(db, "publisher");
            return publisherFails ? Failure : published;
        });

        result.IsRight.Should().Be(!publisherFails);
        _local.Calls.Should().Be(1);
        Orders().Should().Equal(publisherFails ? ["handler"] : ["handler", "publisher"]);
        Rows().Should().HaveCount(publisherFails ? 0 : 1);
    }

    // SQL Server, because SQLite has one writer: the rows of the publisher would block a handler with its own transaction.
    [SqlServerTheory]
    [Trait("Category", "SqlServer")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task IsolatedHandlersKeepTheirWork_OnSqlServer(bool publisherFails)
    {
        await using var database = await SqlServerDatabase.CreateAsync(readCommittedSnapshot: true);
        _services.AddDbContext<OrdersMessagingDbContext>(o => o.UseSqlServer(database.ConnectionString));
        _services.AddEntityFrameworkMessageTransactions<OrdersMessagingDbContext>();
        _services.AddTransactionalMessaging(o => o.ForHandler<LocalHandler>(TransactionPropagation.RequiresNew));
        _services.AddSingleton(_local);
        _services.Configure<MessageHandlerExtractorConfiguration>(o => o.Handlers.Add(typeof(LocalHandler)));
        _services.AddEntityFrameworkOutboxDelivery<OrdersMessagingDbContext>(o => o.Route(typeof(Shipped), "billing", "stock"));
        _provider = _services.BuildServiceProvider();
        await using (var setup = _provider.CreateAsyncScope())
            await setup.ServiceProvider.GetRequiredService<OrdersMessagingDbContext>().Database.EnsureCreatedAsync();
        _local.Run = (db, _, _) =>
        {
            Write(db, "handler");
            return Task.FromResult(Success);
        };

        await using var scope = _provider.CreateAsyncScope();
        var result = await Run(scope.ServiceProvider, async (db, sp, _) =>
        {
            Write(db, "publisher");
            var published = await Publish(sp, new Shipped(7));
            published.Should().BeRight();
            return publisherFails ? Failure : published;
        });

        result.IsRight.Should().Be(!publisherFails);
        _local.Calls.Should().Be(1);
        await using var read = _provider.CreateAsyncScope();
        var stored = read.ServiceProvider.GetRequiredService<OrdersMessagingDbContext>();
        stored.Orders.Select(o => o.Name).OrderBy(n => n).ToList().Should().Equal(publisherFails ? ["handler"] : ["handler", "publisher"]);
        stored.OutboxMessages.Count().Should().Be(publisherFails ? 0 : 2);
    }

    [Theory, Trait("SQLite limitations", Limits)]
    [InlineData(true)]
    [InlineData(false)]
    public async Task EventWithoutHandlerButWithReceiversIsStored(bool commit)
    {
        await using var scope = StartDelivery(handler: false).CreateAsyncScope();

        var result = await Run(scope.ServiceProvider, async (_, sp, _) =>
        {
            (await Publish(sp, new Shipped(7))).Should().BeRight();
            return commit ? Success : Failure;
        });

        result.IsRight.Should().Be(commit);
        _local.Calls.Should().Be(0);
        Rows().Should().HaveCount(commit ? 2 : 0);
    }

    [Theory, Trait("SQLite limitations", Limits)]
    [InlineData(true)]
    [InlineData(false)]
    public async Task EventWithoutReceiverRunsOnlyTheHandlers(bool commit)
    {
        _services.AddSingleton(_local);
        _services.Configure<MessageHandlerExtractorConfiguration>(o => o.Handlers.Add(typeof(LocalHandler)));
        _services.AddEntityFrameworkOutboxDelivery<OrdersMessagingDbContext>();
        await using var scope = Start().CreateAsyncScope();
        _local.Run = (db, _, _) =>
        {
            Write(db, "handler");
            return Task.FromResult(Success);
        };

        var result = await Run(scope.ServiceProvider, async (_, sp, _) =>
        {
            (await Publish(sp, new Shipped(7))).Should().BeRight();
            return commit ? Success : Failure;
        });

        result.IsRight.Should().Be(commit);
        _local.Calls.Should().Be(1);
        Orders().Should().HaveCount(commit ? 1 : 0);
        Rows().Should().BeEmpty();
    }

    [Theory, Trait("SQLite limitations", Limits)]
    [InlineData(true)]
    [InlineData(false)]
    public async Task EventWithNeitherHandlerNorReceiverFails_AndASwallowedFailureStillRollsBack(bool swallowed)
    {
        await using var scope = StartDelivery().CreateAsyncScope();

        var result = await Run(scope.ServiceProvider, async (db, sp, _) =>
        {
            Write(db, "publisher");
            var published = await Publish(sp, new Unrouted());
            published.Should().BeLeft().Which.Should().BeOfType<EventWithoutReceiverException>();
            return swallowed ? Success : published;
        });

        if (swallowed)
            result.Should().BeLeft().Which.Should().BeOfType<TransactionAbortedException>();
        else
            result.Should().BeLeft().Which.Should().BeOfType<EventWithoutReceiverException>();
        Orders().Should().BeEmpty();
        Rows().Should().BeEmpty();
    }

    [Theory, Trait("SQLite limitations", Limits)]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WithOnlyAddOutbox_AnEventWithoutHandlerIsOneRowWithoutReceiver(bool commit)
    {
        _services.AddEntityFrameworkOutbox<OrdersMessagingDbContext>();
        _services.AddOutbox();
        await using var scope = Start().CreateAsyncScope();

        var result = await Run(scope.ServiceProvider, async (_, sp, _) =>
        {
            (await Publish(sp, new Unrouted())).Should().BeRight();
            return commit ? Success : Failure;
        });

        result.IsRight.Should().Be(commit);
        if (commit)
            Rows().Should().ContainSingle().Which.Receiver.Should().BeEmpty();
        else
            Rows().Should().BeEmpty();
    }

    [Fact, Trait("SQLite limitations", Limits)]
    public async Task OutsideATransaction_AFailingHandlerDoesNotTakeTheRowsBack()
    {
        await using var scope = StartDelivery().CreateAsyncScope();
        _local.Run = (db, _, _) =>
        {
            Write(db, "handler");
            return Task.FromResult(Failure);
        };

        var result = await Publish(scope.ServiceProvider, new Shipped(7));

        result.Should().BeLeft().Which.Should().BeOfType<AggregateException>();
        _local.Calls.Should().Be(1);
        Orders().Should().BeEmpty();
        Rows().Should().HaveCount(2);
    }

    [Fact, Trait("SQLite limitations", Limits)]
    public async Task APrivateEventStaysInProcess_AlsoWhenItIsRouted()
    {
        _services.AddEntityFrameworkOutboxDelivery<OrdersMessagingDbContext>(o => o.Route(typeof(Noted), "billing"));
        await using var scope = StartDelivery().CreateAsyncScope();

        (await Publish(scope.ServiceProvider, new Noted())).Should().BeRight();

        _local.Calls.Should().Be(1);
        Rows().Should().BeEmpty();
    }

    [Fact, Trait("SQLite limitations", Limits)]
    public async Task WhenTheRowsCannotBeStored_NoHandlerRuns()
    {
        await using var scope = StartDelivery().CreateAsyncScope();
        using (var db = Read())
            await db.Database.ExecuteSqlRawAsync(
                "CREATE TRIGGER reject_rows BEFORE INSERT ON OutboxMessages BEGIN SELECT RAISE(ABORT, 'no rows'); END");

        var result = await Publish(scope.ServiceProvider, new Shipped(7));

        result.Should().BeLeft().Which.Should().BeOfType<DbUpdateException>();
        _local.Calls.Should().Be(0);
    }
}
