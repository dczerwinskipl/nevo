using System.Data;
using System.Data.Common;
using FluentAssertions.LanguageExt;
using LanguageExt;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs;
using NEvo.Messaging.Cqrs.Commands;
using NEvo.Messaging.Cqrs.Queries;
using NEvo.Messaging.Events;
using NEvo.Messaging.Transactions;
using Outcome = LanguageExt.Either<System.Exception, LanguageExt.Unit>;
using NEvo.Transactions;

namespace NEvo.Messaging.EntityFramework.Tests;

public sealed partial class TransactionScenarioTests
{
    private sealed class InventoryDb(DbContextOptions<InventoryDb> options) : DbContext(options)
    {
        public DbSet<BusinessOrder> Orders => Set<BusinessOrder>();
        public DbSet<Reservation> Reservations => Set<Reservation>();
    }

    private sealed class Reservation
    {
        public Guid Id { get; set; }
    }

    private sealed record CreateOrderCommand(Action? Reject = null, bool Rollback = false) : Command;
    private sealed record OrderCreatedEvent : Event;
    private sealed record ReserveInventoryCommand : Command;
    private sealed record InventoryReservedEvent : Event;
    private sealed record GetAvailableInventoryQuery : Query<Availability>;
    private sealed record Availability(int Quantity, bool Enlisted);

    private sealed class CreateOrderHandler(OrdersMessagingDbContext db, IEventPublisher events)
        : ICommandHandler<CreateOrderCommand>
    {
        public async Task<Outcome> HandleAsync(CreateOrderCommand command, IMessageContext context, CancellationToken token)
        {
            Write(db);
            if (command.Reject != null)
            {
                command.Reject();
                return Failure;
            }
            var result = await events.PublishAsync(new OrderCreatedEvent(), token);
            result.Should().BeRight();
            db.Orders.Single().Name.Should().Be("order");
            db.Orders.AsNoTracking().Single().Name.Should().Be("reserved");
            return command.Rollback ? Failure : Success;
        }
    }

    private sealed class OrderCreatedHandler(ICommandDispatcher commands) : IEventHandler<OrderCreatedEvent>
    {
        public Task<Outcome> HandleAsync(OrderCreatedEvent message, IMessageContext context, CancellationToken token)
            => commands.DispatchAsync(new ReserveInventoryCommand(), token);
    }

    private sealed class ReserveHandler(InventoryDb db, IEventPublisher events) : ICommandHandler<ReserveInventoryCommand>
    {
        public Task<Outcome> HandleAsync(ReserveInventoryCommand command, IMessageContext context, CancellationToken token)
        {
            db.Orders.Single().Name = "reserved";
            db.Reservations.Add(new Reservation { Id = Guid.NewGuid() });
            return events.PublishAsync(new InventoryReservedEvent(), token);
        }
    }

    private sealed class ReservedHandler(IQueryDispatcher queries) : IEventHandler<InventoryReservedEvent>
    {
        public async Task<Outcome> HandleAsync(InventoryReservedEvent message, IMessageContext context, CancellationToken token)
        {
            var result = await queries.DispatchAsync(new GetAvailableInventoryQuery(), token);
            result.Should().BeRight().Which.Should().Be(new Availability(9, true));
            return Success;
        }
    }

    private sealed class InventoryQueryHandler(InventoryDb db) : IQueryHandler<GetAvailableInventoryQuery, Availability>
    {
        public async Task<Either<Exception, Availability>> HandleAsync(GetAvailableInventoryQuery query,
            IMessageContext context, CancellationToken token)
            => new Availability(10 - await db.Reservations.CountAsync(token), db.Database.CurrentTransaction != null);
    }

    [Theory, Trait("SQLite limitations", Limits)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ModuleChainSeesCheckpointsButTrackedOrderStaysStale(bool rollback)
    {
        await using var rootScope = Start(modules: true).CreateAsyncScope();
        var sp = rootScope.ServiceProvider;
        var inventory = sp.GetRequiredService<InventoryDb>();
        inventory.Database.ExecuteSqlRaw("CREATE TABLE Reservations (Id TEXT PRIMARY KEY)");
        var standalone = await sp.GetRequiredService<IQueryDispatcher>().DispatchAsync(new GetAvailableInventoryQuery(), default);
        standalone.Should().BeRight().Which.Should().Be(new Availability(10, false));

        var result = await sp.GetRequiredService<ICommandDispatcher>().DispatchAsync(new CreateOrderCommand(Rollback: rollback), default);
        if (rollback)
            result.Should().BeLeft().Which.Message.Should().Be("Rejected");
        else
            result.Should().BeRight();

        using var read = Read();
        read.Orders.Select(o => o.Name).ToArray().Should().Equal(rollback ? Array.Empty<string>() : new[] { "reserved" });
        inventory.Reservations.AsNoTracking().Count().Should().Be(rollback ? 0 : 1);
    }

    [Fact, Trait("SQLite limitations", Limits)]
    public async Task ConfigureCqrsChangesBothDefaultBoundaries()
    {
        await using var scope = Start(o => o.ConfigureCqrs(c =>
        {
            c.DefaultCommandPropagation = TransactionPropagation.Suppress;
            c.DefaultQueryPropagation = TransactionPropagation.Required;
        }), modules: true).CreateAsyncScope();
        var sp = scope.ServiceProvider;
        sp.GetRequiredService<InventoryDb>().Database.ExecuteSqlRaw("CREATE TABLE Reservations (Id TEXT PRIMARY KEY)");
        (await Run(sp, (db, _, _) =>
        {
            db.Database.CurrentTransaction.Should().BeNull();
            return Task.FromResult(Success);
        })).Should().BeRight();
        (await sp.GetRequiredService<IQueryDispatcher>().DispatchAsync(new GetAvailableInventoryQuery(), default))
            .Should().BeRight().Which.Should().Be(new Availability(10, true));
    }

    // SQLite normally acquires its writer lock at begin. Defer it until the outer handler writes.
    private sealed class DeferredBegin(IsolationLevel isolation = IsolationLevel.Serializable) : DbTransactionInterceptor
    {
        public override ValueTask<InterceptionResult<DbTransaction>> TransactionStartingAsync(DbConnection connection,
            TransactionStartingEventData data, InterceptionResult<DbTransaction> result, CancellationToken token = default)
            => new(InterceptionResult<DbTransaction>.SuppressWithResult(((SqliteConnection)connection).BeginTransaction(isolation, deferred: true)));
    }

    [Theory, Trait("SQLite limitations", Limits)]
    [InlineData(TransactionPropagation.RequiresNew, false)]
    [InlineData(TransactionPropagation.RequiresNew, true)]
    [InlineData(TransactionPropagation.Suppress, false)]
    public async Task InnerWriteUsesIndependentConnectionAndOutcome(TransactionPropagation mode, bool rejectInner)
    {
        await using var scope = Start(o => o.ForMessage<Work>(mode), interceptor: new DeferredBegin()).CreateAsyncScope();
        // The outer message must remain Required.
        var result = await scope.ServiceProvider.GetRequiredService<ICommandDispatcher>()
            .DispatchAsync(new Outer(async (outer, sp, _) =>
            {
                var innerResult = await Run(sp, async (inner, _, _) =>
                {
                    inner.Should().NotBeSameAs(outer);
                    inner.Database.GetDbConnection().Should().NotBeSameAs(outer.Database.GetDbConnection());
                    (inner.Database.CurrentTransaction != null).Should().Be(mode == TransactionPropagation.RequiresNew);
                    Write(inner, "inner");
                    await inner.SaveChangesAsync();
                    return rejectInner ? Failure : Success;
                });
                if (rejectInner)
                    innerResult.Should().BeLeft().Which.Message.Should().Be("Rejected");
                else
                    innerResult.Should().BeRight();
                Write(outer, "outer");
                await outer.SaveChangesAsync();
                return rejectInner ? Success : Failure;
            }), default);
        if (rejectInner)
            result.Should().BeRight();
        else
            result.Should().BeLeft().Which.Message.Should().Be("Rejected");
        using var read = Read();
        read.Orders.Single().Name.Should().Be(rejectInner ? "outer" : "inner");
    }

    private sealed record Outer(ActionInScope Run) : Command;
    private sealed class OuterHandler(OrdersMessagingDbContext db, IServiceProvider sp) : ICommandHandler<Outer>
    {
        public Task<Outcome> HandleAsync(Outer command, IMessageContext context, CancellationToken token)
            => command.Run(db, sp, context);
    }
}
