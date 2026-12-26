using FluentAssertions.LanguageExt;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using NEvo.Messaging.Context;
using NEvo.Messaging.Events;
using NEvo.Messaging.Transactions;
using Outcome = LanguageExt.Either<System.Exception, LanguageExt.Unit>;
using NEvo.Transactions;

namespace NEvo.Messaging.EntityFramework.Tests;

public sealed partial class TransactionScenarioTests
{
    private record Sequence(ActionInScope A, ActionInScope B, ActionInScope C) : Event;
    private sealed record FanOut(ActionInScope A, ActionInScope B) : Event;

    private sealed class First(OrdersMessagingDbContext db, IServiceProvider sp)
        : IEventHandler<Sequence>, IEventHandler<FanOut>
    {
        public Task<Outcome> HandleAsync(Sequence e, IMessageContext c, CancellationToken token) => e.A(db, sp, c);
        public Task<Outcome> HandleAsync(FanOut e, IMessageContext c, CancellationToken token) => e.A(db, sp, c);
    }

    private sealed class Second(OrdersMessagingDbContext db, IServiceProvider sp)
        : IEventHandler<Sequence>, IEventHandler<FanOut>
    {
        public Task<Outcome> HandleAsync(Sequence e, IMessageContext c, CancellationToken token) => e.B(db, sp, c);
        public Task<Outcome> HandleAsync(FanOut e, IMessageContext c, CancellationToken token) => e.B(db, sp, c);
    }

    private sealed class Last(OrdersMessagingDbContext db, IServiceProvider sp) : IEventHandler<Sequence>
    {
        public Task<Outcome> HandleAsync(Sequence e, IMessageContext c, CancellationToken token) => e.C(db, sp, c);
    }

    private static Task<Outcome> Publish(IServiceProvider sp, Event message)
        => sp.GetRequiredService<IEventPublisher>().PublishAsync(message, default);

    [Theory, Trait("SQLite limitations", Limits)]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SwallowedSequentialPersistenceFailureAbortsPublisher(bool failHandlerInbox)
    {
        _services.AddInbox(o => o.EnableHandlerLevel = failHandlerInbox);
        var root = Start(inbox: true);
        await using var scope = root.CreateAsyncScope();
        var siblings = 0;
        Task<Outcome> Sibling(OrdersMessagingDbContext db, IServiceProvider sp, IMessageContext context)
        {
            siblings++;
            return Task.FromResult(Success);
        }

        var result = await Run(scope.ServiceProvider, async (db, sp, _) =>
        {
            // Persist real business and inbox rows before the failing event.
            (await Run(sp, (orders, _, _) =>
            {
                Write(orders);
                return Task.FromResult(Success);
            })).Should().BeRight();
            db.InboxProcessedMessages.Count().Should().Be(1);
            db.Orders.Count().Should().Be(1);
            await db.Database.ExecuteSqlRawAsync(failHandlerInbox
                ? "CREATE TRIGGER reject_insert BEFORE INSERT ON InboxProcessedHandlers BEGIN SELECT RAISE(ABORT, 'handler inbox failed'); END"
                : "CREATE TRIGGER reject_insert BEFORE INSERT ON OutboxMessages BEGIN SELECT RAISE(ABORT, 'outbox failed'); END");

            var outcome = await Publish(sp, new Sequence(async (shared, services, _) =>
            {
                shared.Should().BeSameAs(db);
                (await services.GetRequiredService<IMessageOutbox>().SaveMessageAsync(
                    new(Guid.NewGuid(), "event", "payload", new()))).Should().BeRight();
                if (failHandlerInbox)
                    return Success; // Registration flushes the outbox before inserting the handler row.

                // Joined dispatch checkpoints the staged outbox before invoking the command.
                return await Run(services, (_, _, _) => throw new InvalidOperationException("Checkpoint was skipped"));
            }, Sibling, Sibling));

            var error = outcome.Should().BeLeft().Which.Should().BeOfType<AggregateException>()
                .Which.InnerExceptions.Should().ContainSingle().Which;
            error.GetBaseException().Should().BeOfType<SqliteException>().Which.Message
                .Should().Contain(failHandlerInbox ? "handler inbox failed" : "outbox failed");
            // Allow subsequent publisher inbox writes. Only rollback-only state should prevent commit.
            await db.Database.ExecuteSqlRawAsync("DROP TRIGGER reject_insert");
            return Success;
        });

        result.Should().BeLeft().Which.Should().BeOfType<TransactionAbortedException>();
        siblings.Should().Be(0);
        await using var fresh = root.CreateAsyncScope();
        var read = fresh.ServiceProvider.GetRequiredService<OrdersMessagingDbContext>();
        read.Orders.Should().BeEmpty();
        read.InboxProcessedMessages.Should().BeEmpty();
        read.InboxProcessedHandlers.Should().BeEmpty();
        read.OutboxMessages.Should().BeEmpty();
    }

    [Fact, Trait("SQLite limitations", Limits)]
    public async Task ParallelHandlersHaveSeparateContextsAndRestorePublisher()
    {
        await using var scope = Start().CreateAsyncScope();
        var seen = new System.Collections.Concurrent.ConcurrentBag<(DbContext Db, MessageContextHeaders Headers)>();
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task<Outcome> Observe(OrdersMessagingDbContext db, IServiceProvider sp, IMessageContext context)
        {
            seen.Add((db, context.Headers));
            if (seen.Count == 2)
                ready.TrySetResult();
            await ready.Task.WaitAsync(TimeSpan.FromSeconds(5));
            db.Database.CurrentTransaction.Should().BeNull();
            sp.GetRequiredService<IMessageContextAccessor>().MessageContext.Should().BeSameAs(context);
            context.Headers["child"] = "value";
            return Success;
        }

        var result = await Run(scope.ServiceProvider, async (db, sp, parent) =>
        {
            var outcome = await Publish(sp, new FanOut(Observe, Observe));
            sp.GetRequiredService<IMessageContextAccessor>().MessageContext.Should().BeSameAs(parent);
            parent.Headers.ContainsKey("child").Should().BeFalse();
            seen.Select(x => x.Db).Should().NotContain(db);
            return outcome;
        });
        result.Should().BeRight();
        seen.Should().HaveCount(2);
        seen.First().Db.Should().NotBeSameAs(seen.Last().Db);
        seen.First().Headers.Should().NotBeSameAs(seen.Last().Headers);
    }

    [Theory, Trait("SQLite limitations", Limits)]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ParallelEventCannotShareTransaction(bool nested)
    {
        await using var scope = Start(o => o.ForMessage<FanOut>(TransactionPropagation.Required)).CreateAsyncScope();
        var message = new FanOut((_, _, _) => throw new Exception(), (_, _, _) => throw new Exception());
        var sp = scope.ServiceProvider;
        var result = nested ? await Run(sp, (_, child, _) => Publish(child, message)) : await Publish(sp, message);
        result.Should().BeLeft().Which.Should().BeOfType<TransactionGuaranteeException>();
    }

    [Fact, Trait("SQLite limitations", Limits)]
    public async Task ParallelRedeliverySkipsOnlyCommittedHandler()
    {
        var root = Start(o => o.DefaultParallelEventHandlerPropagation = TransactionPropagation.RequiresNew, inbox: true);
        int a = 0, b = 0;
        var message = new FanOut((db, _, _) =>
        {
            a++;
            Write(db, "a");
            return Task.FromResult(Success);
        }, (db, _, _) =>
        {
            Write(db, "b");
            return Task.FromResult(++b == 1 ? Failure : Success);
        });
        await using var initial = root.CreateAsyncScope();
        (await Publish(initial.ServiceProvider, message)).Should().BeLeft().Which.Should().BeOfType<AggregateException>();
        using var read = Read();
        read.Orders.Single().Name.Should().Be("a");
        read.InboxProcessedHandlers.Count().Should().Be(1);

        await using var next = root.CreateAsyncScope();
        (await Publish(next.ServiceProvider, message)).Should().BeRight();
        (a, b).Should().Be((1, 2));
        read.Orders.Select(o => o.Name).ToArray().Should().BeEquivalentTo("a", "b");
        read.InboxProcessedHandlers.Count().Should().Be(2);
        read.InboxProcessedMessages.Should().BeEmpty();
    }

    [Theory, Trait("SQLite limitations", Limits)]
    [InlineData(TransactionPropagation.Suppress, false)]
    [InlineData(TransactionPropagation.RequiresNew, false)]
    [InlineData(TransactionPropagation.Suppress, true)]
    [InlineData(TransactionPropagation.RequiresNew, true)]
    [InlineData(TransactionPropagation.RequiresNew, false, true)]
    public async Task IsolatedFailureAllowsSiblingsUntilSharedFailure(TransactionPropagation mode, bool mixed, bool cancel = false)
    {
        await using var scope = Start(o => o.ForHandler<First>(mode), interceptor: new DeferredBegin()).CreateAsyncScope();
        var calls = new List<int>();
        var result = await Run(scope.ServiceProvider, async (db, sp, context) =>
        {
            var outcome = await Publish(sp, new Sequence(async (isolated, _, _) =>
            {
                calls.Add(1);
                if (mode == TransactionPropagation.RequiresNew)
                {
                    Write(isolated, "isolated");
                    await isolated.SaveChangesAsync();
                    isolated.Orders.Single().Name.Should().Be("isolated");
                }
                return cancel ? new OperationCanceledException() : Failure;
            }, (shared, _, _) =>
            {
                calls.Add(2);
                Write(shared, "shared");
                return Task.FromResult(mixed ? Failure : Success);
            }, (_, _, _) =>
            {
                calls.Add(3);
                return Task.FromResult(Success);
            }));
            var errors = outcome.Should().BeLeft().Which.Should().BeOfType<AggregateException>().Which.InnerExceptions;
            errors.Should().HaveCount(mixed ? 2 : 1);
            if (cancel)
                errors[0].Should().BeOfType<OperationCanceledException>();
            else
                errors[0].Should().BeOfType<IsolatedHandlerException>().Which.InnerException
                    .Should().BeOfType<InvalidOperationException>().Which.Message.Should().Be("Rejected");
            context.GetTransactionContext().IsRollbackOnly.Should().Be(mixed || cancel);
            Write(db, "command");
            await db.SaveChangesAsync();
            return Success;
        });
        if (mixed || cancel)
            result.Should().BeLeft().Which.Should().BeOfType<TransactionAbortedException>();
        else
            result.Should().BeRight();
        calls.Should().Equal(mixed ? new[] { 1, 2 } : new[] { 1, 2, 3 });
        using var read = Read();
        read.Orders.Select(o => o.Name).ToArray().Should().BeEquivalentTo(
            mixed || cancel ? Array.Empty<string>() : new[] { "command", "shared" });
    }

    [Fact, Trait("SQLite limitations", Limits)]
    public async Task ParallelHandlerCannotJoinPublishingCommand()
    {
        await using var scope = Start(o => o.ForHandler<First>(TransactionPropagation.Required)).CreateAsyncScope();
        var result = await Run(scope.ServiceProvider, (_, sp, _) => Publish(sp, new FanOut(
            (_, _, _) => throw new InvalidOperationException(), (_, _, _) => Task.FromResult(Success))));
        result.Should().BeLeft().Which.Should().BeOfType<AggregateException>().Which.InnerExceptions
            .Should().ContainSingle().Which.Should().BeOfType<TransactionGuaranteeException>();
    }

    [Theory, Trait("SQLite limitations", Limits)]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RootEventRollsBackSharedWriteAfterIsolatedFailureOrCancellation(bool cancel)
    {
        await using var scope = Start(o => o.ForHandler<Second>(TransactionPropagation.Suppress)).CreateAsyncScope();
        var outcome = await Publish(scope.ServiceProvider, new Sequence(async (db, _, _) =>
        {
            Write(db);
            await db.SaveChangesAsync();
            return Success;
        }, (_, _, _) => Task.FromResult<Outcome>(cancel ? new OperationCanceledException() : Failure),
            (_, _, _) => Task.FromResult(Success)));
        var error = outcome.Should().BeLeft().Which.Should().BeOfType<AggregateException>().Which.InnerExceptions
            .Should().ContainSingle().Which;
        if (cancel)
            error.Should().BeOfType<OperationCanceledException>();
        else
            error.Should().BeOfType<IsolatedHandlerException>();
        using var read = Read();
        read.Orders.Should().BeEmpty();
    }

    [Theory, Trait("SQLite limitations", Limits)]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RootRedeliverySkipsCommittedRequiresNewOnlyWithHandlerInbox(bool handlerInbox)
    {
        _services.AddInbox(o => o.EnableHandlerLevel = handlerInbox);
        var root = Start(o =>
        {
            o.ForHandler<First>(TransactionPropagation.RequiresNew);
            o.ForHandler<Second>(TransactionPropagation.Suppress);
        }, inbox: true, interceptor: new DeferredBegin(System.Data.IsolationLevel.ReadUncommitted));
        // Complete independent inbox writes before the shared handler takes SQLite's writer lock.
        int committed = 0, shared = 0, suppressed = 0;
        var message = new Sequence((db, _, _) =>
        {
            Write(db, $"independent-{++committed}");
            return Task.FromResult(Success);
        }, (_, _, _) => Task.FromResult(++suppressed == 1 ? Failure : Success), async (db, _, _) =>
        {
            Write(db, $"shared-{++shared}");
            await db.SaveChangesAsync();
            return Success;
        });

        await using (var initial = root.CreateAsyncScope())
        {
            (await Publish(initial.ServiceProvider, message)).Should().BeLeft().Which.Should().BeOfType<AggregateException>()
                .Which.InnerExceptions.Should().ContainSingle().Which.Should().BeOfType<IsolatedHandlerException>()
                .Which.HandlerType.Should().Be(typeof(Second));
        }
        using (var first = Read())
        {
            first.Orders.Single().Name.Should().Be("independent-1");
            first.InboxProcessedMessages.Count().Should().Be(0);
            first.InboxProcessedHandlers.Count().Should().Be(handlerInbox ? 1 : 0);
        }

        await using var next = root.CreateAsyncScope();
        // A redelivery starts a new root pipeline without the first delivery's ambient context.
        Task<Outcome> redelivery;
        using (ExecutionContext.SuppressFlow())
            redelivery = Task.Run(() => Publish(next.ServiceProvider, message));
        (await redelivery).Should().BeRight();
        (committed, shared, suppressed).Should().Be((handlerInbox ? 1 : 2, 2, 2));
        using var read = Read();
        read.Orders.Select(o => o.Name).ToArray().Should().BeEquivalentTo(handlerInbox
            ? new[] { "independent-1", "shared-2" }
            : new[] { "independent-1", "independent-2", "shared-2" });
    }

    [Theory, Trait("SQLite limitations", Limits)]
    [InlineData(TransactionPropagation.Suppress)]
    [InlineData(TransactionPropagation.Required)]
    public async Task SequentialWritesFollowEventTransaction(TransactionPropagation mode)
    {
        await using var scope = Start(o => o.ForMessage<Sequence>(mode)).CreateAsyncScope();
        var count = 0;
        Guid? transaction = null;
        async Task<Outcome> Observe(OrdersMessagingDbContext db, IServiceProvider sp, IMessageContext context)
        {
            var current = db.Database.CurrentTransaction;
            if (mode == TransactionPropagation.Suppress)
                current.Should().BeNull();
            else
            {
                current.Should().NotBeNull();
                transaction ??= current!.TransactionId;
                current!.TransactionId.Should().Be(transaction.Value);
            }
            Write(db, (++count).ToString());
            await db.SaveChangesAsync();
            return count == 3 ? Failure : Success;
        }
        (await Publish(scope.ServiceProvider, new Sequence(Observe, Observe, Observe))).Should().BeLeft()
            .Which.Should().BeOfType<AggregateException>().Which.InnerExceptions.Should().ContainSingle()
            .Which.Message.Should().Be("Rejected");
        count.Should().Be(3);
        using var read = Read();
        read.Orders.Count().Should().Be(mode == TransactionPropagation.Suppress ? 3 : 0);
    }
}
