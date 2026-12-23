using System.Data;
using FluentAssertions.LanguageExt;
using LanguageExt;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Commands;
using NEvo.Messaging.Events;
using NEvo.Messaging.Handling;
using NEvo.Messaging.Handling.Middleware;
using NEvo.Messaging.Transactions;
using Polly;
using Outcome = LanguageExt.Either<System.Exception, LanguageExt.Unit>;
using NEvo.Transactions;

namespace NEvo.Messaging.EntityFramework.Tests;

public sealed partial class TransactionScenarioTests : IDisposable
{
    private const string Limits = "Does not verify SQL Server locking, RCSI, deadlocks, schemas, non-key IDENTITY or SQL Server execution strategy network faults.";
    private readonly SqliteConnection _keeper = new($"Data Source={Guid.NewGuid():N};Mode=Memory;Cache=Shared;Pooling=False;Default Timeout=1");
    private readonly ServiceCollection _services = new();
    private ServiceProvider? _provider;
    private static readonly Outcome Success = Unit.Default;
    private static readonly Outcome Failure = new InvalidOperationException("Rejected");

    public TransactionScenarioTests()
    {
        _keeper.Open();
        using var db = Read();
        db.Database.EnsureCreated();
        _services.AddSingleton<ILogger<MessageHandlerAdapter>>(NullLogger<MessageHandlerAdapter>.Instance);
        _services.AddMessages();
        _services.AddCommands();
        _services.AddQueries();
        _services.AddEvents(o => o.ForEvent<FanOut>(EventExecutionMode.Parallel));
        _services.Configure<MessageHandlerExtractorConfiguration>(o =>
        {
            foreach (var type in new[]
            {
                typeof(WorkHandler), typeof(ConflictHandler), typeof(CreateOrderHandler), typeof(OrderCreatedHandler),
                typeof(ReserveHandler), typeof(ReservedHandler), typeof(InventoryQueryHandler),
                typeof(First), typeof(Second), typeof(Last), typeof(OuterHandler)
            })
                o.Handlers.Add(type);
        });
    }

    private OrdersMessagingDbContext Read() =>
        new(new DbContextOptionsBuilder<OrdersMessagingDbContext>().UseSqlite(_keeper).Options);

    private IServiceProvider Start(Action<TransactionalMessagingOptions>? configure = null,
        bool modules = false, bool inbox = false, bool provider = true, IInterceptor? interceptor = null,
        bool retryStrategy = false)
    {
        if (modules)
        {
            _services.AddEntityFrameworkSharedConnection(_ => new SqliteConnection(_keeper.ConnectionString));
            _services.AddTransactionalDbContext<OrdersMessagingDbContext>((_, c, o) => o.UseSqlite(c));
            _services.AddTransactionalDbContext<InventoryDb>((_, c, o) => o.UseSqlite(c));
            _services.AddEntityFrameworkMessageTransactions();
        }
        else
        {
            _services.AddDbContext<OrdersMessagingDbContext>(o =>
            {
                o.UseSqlite(_keeper.ConnectionString, sqlite =>
                {
                    if (retryStrategy)
                        sqlite.ExecutionStrategy(d => new RetryStrategy(d));
                });
                if (interceptor != null)
                    o.AddInterceptors(interceptor);
            });
            if (provider)
                _services.AddEntityFrameworkMessageTransactions<OrdersMessagingDbContext>();
        }
        _services.AddTransactionalMessaging(configure);
        if (inbox)
        {
            _services.AddEntityFrameworkInbox<OrdersMessagingDbContext>();
            _services.AddEntityFrameworkOutbox<OrdersMessagingDbContext>();
            _services.AddInbox();
        }
        return _provider = _services.BuildServiceProvider();
    }

    public void Dispose()
    {
        _provider?.Dispose();
        _keeper.Dispose();
    }

    private delegate Task<Outcome> ActionInScope(OrdersMessagingDbContext db, IServiceProvider sp, IMessageContext context);
    private sealed record Work(ActionInScope Run) : Command;
    private sealed class WorkHandler(OrdersMessagingDbContext db, IServiceProvider sp) : ICommandHandler<Work>
    {
        public Task<Outcome> HandleAsync(Work message, IMessageContext context, CancellationToken token)
            => message.Run(db, sp, context);
    }

    private static Task<Outcome> Run(IServiceProvider sp, ActionInScope run, CancellationToken token = default)
        => sp.GetRequiredService<ICommandDispatcher>().DispatchAsync(new Work(run), token);

    private static void Write(OrdersMessagingDbContext db, string name = "order")
        => db.Orders.Add(new BusinessOrder { Id = Guid.NewGuid(), Name = name });

    [Theory, Trait("SQLite limitations", Limits)]
    [InlineData("commit")]
    [InlineData("left")]
    [InlineData("throw")]
    public async Task ExplicitSaveFlushesOnceAndRemainsSubjectToHandlerOutcome(string outcome)
    {
        var saves = new Saves();
        await using var scope = Start(interceptor: saves).CreateAsyncScope();
        var result = await Run(scope.ServiceProvider, async (db, _, _) =>
        {
            db.Database.CurrentTransaction.Should().NotBeNull();
            Write(db);
            await db.SaveChangesAsync();
            db.Orders.Count().Should().Be(1);
            return outcome switch
            {
                "commit" => Success,
                "left" => Failure,
                _ => throw new InvalidOperationException("Rejected")
            };
        });
        if (outcome == "commit")
            result.Should().BeRight();
        else
            result.Should().BeLeft().Which.Message.Should().Be("Rejected");
        saves.Count.Should().Be(1);
        using var read = Read();
        read.Orders.Count().Should().Be(outcome == "commit" ? 1 : 0);
    }

    private sealed class Saves : SaveChangesInterceptor
    {
        public int Count;
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData data,
            InterceptionResult<int> result, CancellationToken token = default)
        {
            Count++;
            return new(result);
        }
    }

    [Theory, Trait("SQLite limitations", Limits)]
    [InlineData(TransactionPropagation.Required)]
    [InlineData(TransactionPropagation.Supports)]
    public async Task SwallowedJoinedFailureAbortsEvenWithPolly(TransactionPropagation propagation)
    {
        _services.AddSingleton<IPollyMessageHandlingPolicyProvider, RetryPolicy>();
        _services.AddMessageProcessingHandlerMiddleware<PollyPolicyMessageProcessingMiddleware>(MessageProcessingHandlerStage.Resilience);
        await using var scope = Start(o => o.ForMessage<CreateOrderCommand>(propagation)).CreateAsyncScope();
        var calls = 0;
        var result = await Run(scope.ServiceProvider, async (db, sp, _) =>
        {
            Write(db);
            var nested = await sp.GetRequiredService<ICommandDispatcher>().DispatchAsync(
                new CreateOrderCommand(() => calls++), default);
            nested.Should().BeLeft();
            return Success;
        });
        result.Should().BeLeft().Which.Should().BeOfType<TransactionAbortedException>();
        calls.Should().Be(1);
        using var read = Read();
        read.Orders.Should().BeEmpty();
    }

    private sealed class RetryPolicy : IPollyMessageHandlingPolicyProvider
    {
        public IAsyncPolicy<Either<Exception, object>> For(IMessageHandler handler, IMessage message, IMessageContext context)
            => Policy<Either<Exception, object>>.HandleResult(r => r.IsLeft).RetryAsync(3);
    }

    [Theory, Trait("SQLite limitations", Limits)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InboxBusinessAndOrderedOutboxAreAtomic(bool fail)
    {
        var root = Start(inbox: true);
        await using var scope = root.CreateAsyncScope();
        var headers = new MessageContextHeaders { CorrelationId = "corr", CausationId = "cause", ["custom"] = "żółć" };
        async Task<Outcome> Save(OrdersMessagingDbContext db, IServiceProvider sp, IMessageContext context)
        {
            Write(db);
            foreach (var payload in new[] { "z", "a" })
                (await sp.GetRequiredService<IMessageOutbox>().SaveMessageAsync(
                    new(Guid.NewGuid(), "event", payload, headers))).Should().BeRight();
            return Success;
        }

        if (fail)
        {
            var result = await Run(scope.ServiceProvider, async (db, sp, _) =>
            {
                (await Run(sp, Save)).Should().BeRight();
                db.InboxProcessedMessages.Count().Should().Be(1);
                db.OutboxMessages.Count().Should().Be(2);
                db.Orders.Count().Should().Be(1);
                return Failure;
            });
            result.Should().BeLeft().Which.Message.Should().Be("Rejected");
        }
        else
            (await Run(scope.ServiceProvider, Save)).Should().BeRight();
        using var read = Read();
        read.Orders.Count().Should().Be(fail ? 0 : 1);
        read.InboxProcessedMessages.Count().Should().Be(fail ? 0 : 1);
        await using var fresh = root.CreateAsyncScope();
        var rows = (await fresh.ServiceProvider.GetRequiredService<IMessageOutbox>().GetMessagesToPublishAsync(10))
            .Should().BeRight().Which;
        rows.Select(x => x.Payload).Should().Equal(fail ? Array.Empty<string>() : new[] { "z", "a" });
        foreach (var row in rows)
            row.Headers.Should().BeEquivalentTo(headers);
    }

    [Fact, Trait("SQLite limitations", Limits)]
    public async Task DuplicateAfterInboxCheckRollsBackLosingWrite()
    {
        // SQLite shared cache needs a deferred read-uncommitted transaction to let the second
        // delivery commit between the first delivery's negative lookup and its registration.
        var root = Start(inbox: true, interceptor: new DeferredBegin(IsolationLevel.ReadUncommitted));
        await using var scope = root.CreateAsyncScope();
        var deliveries = 0;
        Work message = null!;
        message = new Work(async (db, _, _) =>
        {
            if (++deliveries == 2)
            {
                Write(db, "winner");
                return Success;
            }
            await using var other = root.CreateAsyncScope();
            // A second delivery starts a root pipeline without inheriting the publisher context.
            Task<Outcome> winner;
            using (ExecutionContext.SuppressFlow())
                winner = Task.Run(() => other.ServiceProvider.GetRequiredService<ICommandDispatcher>()
                    .DispatchAsync(message, default));
            (await winner).Should().BeRight();
            Write(db, "loser");
            return Success;
        });
        var result = await scope.ServiceProvider.GetRequiredService<ICommandDispatcher>().DispatchAsync(message, default);
        result.Should().BeLeft().Which.Should().BeOfType<DuplicateMessageProcessingException>();
        using var read = Read();
        read.Orders.Single().Name.Should().Be("winner");
        read.InboxProcessedMessages.Single().MessageId.Should().Be(message.Id);
    }
}
