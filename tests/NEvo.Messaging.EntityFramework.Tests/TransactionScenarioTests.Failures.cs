using System.Data;
using System.Data.Common;
using FluentAssertions.LanguageExt;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Commands;
using NEvo.Messaging.Events;
using NEvo.Messaging.Handling;
using NEvo.Messaging.Handling.Middleware;
using NEvo.Messaging.Transactions;
using Outcome = LanguageExt.Either<System.Exception, LanguageExt.Unit>;
using NEvo.Transactions;

namespace NEvo.Messaging.EntityFramework.Tests;

public sealed partial class TransactionScenarioTests
{
    [Transactional]
    private sealed record Conflict : Command;

    [Transactional(TransactionPropagation.Suppress)]
    private sealed class ConflictHandler : ICommandHandler<Conflict>
    {
        public Task<Outcome> HandleAsync(Conflict message, IMessageContext context, CancellationToken token)
            => throw new InvalidOperationException();
    }

    [Theory, Trait("SQLite limitations", Limits)]
    [InlineData("attributes")]
    [InlineData("provider")]
    [InlineData("inbox")]
    public async Task InvalidConfigurationFailsBeforeHandler(string error)
    {
        if (error == "inbox")
            _services.AddMessageProcessingMiddleware<InboxMessageProcessingMiddleware>(MessageProcessingStage.TransactionRetry);
        await using var scope = Start(inbox: error == "inbox", provider: error != "provider").CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var result = error == "attributes"
            ? await sp.GetRequiredService<ICommandDispatcher>().DispatchAsync(new Conflict(), default)
            : await Run(sp, (_, _, _) => throw new InvalidOperationException());
        result.Should().BeLeft().Which.Should().BeOfType<TransactionConfigurationException>();
    }

    [Theory, Trait("SQLite limitations", Limits)]
    [InlineData(true)]
    [InlineData(false)]
    public async Task JoinedCommandCannotChangeStoreOrIsolation(bool store)
    {
        await using var scope = Start(o =>
        {
            o.DefaultIsolationLevel = IsolationLevel.Serializable;
            o.ForMessage<CreateOrderCommand>(TransactionPropagation.Required,
                store ? null : IsolationLevel.ReadCommitted, store ? "other" : null);
        }).CreateAsyncScope();
        var result = await Run(scope.ServiceProvider, async (db, sp, _) =>
        {
            Write(db);
            return await sp.GetRequiredService<ICommandDispatcher>().DispatchAsync(new CreateOrderCommand(), default);
        });
        result.Should().BeLeft().Which.Should().BeOfType<TransactionGuaranteeException>();
        using var read = Read();
        read.Orders.Should().BeEmpty();
    }

    [Fact, Trait("SQLite limitations", Limits)]
    public async Task OutboxOnSeparateConnectionCannotJoin()
    {
        _services.AddDbContext<DetachedMessagingDbContext>(o => o.UseSqlite(_keeper.ConnectionString));
        _services.AddEntityFrameworkOutbox<DetachedMessagingDbContext>();
        await using var scope = Start().CreateAsyncScope();
        var result = await Run(scope.ServiceProvider, (db, sp, _) =>
        {
            Write(db);
            return sp.GetRequiredService<IMessageOutbox>().SaveMessageAsync(new(Guid.NewGuid(), "event", "payload", new()));
        });
        result.Should().BeLeft().Which.Should().BeOfType<TransactionGuaranteeException>();
        using var read = Read();
        read.Orders.Should().BeEmpty();
        read.OutboxMessages.Should().BeEmpty();
    }

    private sealed class RetryStrategy(ExecutionStrategyDependencies dependencies)
        : ExecutionStrategy(dependencies, 3, TimeSpan.Zero)
    {
        protected override bool ShouldRetryOn(Exception exception) => true;
    }

    [Transactional(StoreKey = "A")]
    private sealed record Merged : Command;

    [Transactional(IsolationLevel = IsolationLevel.Serializable, Retry = TransactionRetryMode.Enabled)]
    private sealed class MergedHandler(OrdersMessagingDbContext db) : ICommandHandler<Merged>
    {
        public Task<Outcome> HandleAsync(Merged message, IMessageContext context, CancellationToken token)
        {
            var boundary = context.GetTransactionContext().CurrentTransaction!;
            boundary.StoreKey.Should().Be("A");
            boundary.IsolationLevel.Should().Be(IsolationLevel.Serializable);
            db.Database.CurrentTransaction!.GetDbTransaction().IsolationLevel.Should().Be(IsolationLevel.Serializable);
            Write(db);
            return Task.FromResult(Success);
        }
    }

    [Fact, Trait("SQLite limitations", Limits)]
    public async Task ComplementaryAttributesOpenNamedStoreWithHandlerIsolation()
    {
        _services.Configure<MessageHandlerExtractorConfiguration>(o => o.Handlers.Add(typeof(MergedHandler)));
        _services.AddEntityFrameworkMessageTransactions<OrdersMessagingDbContext>("A");
        await using var scope = Start(o => o.DefaultIsolationLevel = IsolationLevel.ReadUncommitted,
            provider: false).CreateAsyncScope();
        var result = await scope.ServiceProvider.GetRequiredService<ICommandDispatcher>()
            .DispatchAsync(new Merged(), default);
        result.Should().BeRight();
        using var read = Read();
        read.Orders.Should().ContainSingle();
    }

    private sealed class DisableRetries : IMessageTransactionPolicyContributor
    {
        public bool TryGetDefaultPolicy(IMessage message, EventExecutionMode? mode, out TransactionPolicy policy)
        {
            policy = new(TransactionPropagation.Required, RetryMode: TransactionRetryMode.Disabled);
            return message is Work;
        }
    }

    private static void EnableRetries(TransactionalMessagingOptions options)
    {
        options.DefaultRetryMode = TransactionRetryMode.Enabled;
        options.Retry.BaseDelay = TimeSpan.Zero;
    }

    [Theory, Trait("SQLite limitations", Limits)]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true, true)]
    public async Task OnlyOptedInTransientRollbackReplaysWithFreshState(bool enabled, bool transient, bool contributorDisables = false)
    {
        if (contributorDisables)
            _services.Insert(0, ServiceDescriptor.Singleton<IMessageTransactionPolicyContributor, DisableRetries>());
        await using var scope = Start(enabled ? EnableRetries : null, retryStrategy: true).CreateAsyncScope();
        var attempts = new List<(Guid Db, IServiceProvider Scope)>();
        var result = await Run(scope.ServiceProvider, async (db, sp, _) =>
        {
            attempts.Add((db.ContextId.InstanceId, sp));
            db.ChangeTracker.Entries().Should().BeEmpty();
            Write(db, attempts.Count.ToString());
            await db.SaveChangesAsync();
            if (attempts.Count > 1)
                return Success;
            return transient ? new TimeoutException() : Failure;
        });
        using var read = Read();
        if (enabled && transient && !contributorDisables)
        {
            result.Should().BeRight();
            attempts.Should().HaveCount(2);
            attempts[0].Db.Should().NotBe(attempts[1].Db);
            attempts[0].Scope.Should().NotBeSameAs(attempts[1].Scope);
            read.Orders.Single().Name.Should().Be("2");
        }
        else
        {
            var error = result.Should().BeLeft().Which;
            if (transient)
                error.Should().BeOfType<TimeoutException>();
            attempts.Should().ContainSingle();
            read.Orders.Should().BeEmpty();
        }
    }

    private sealed class Faults : DbTransactionInterceptor
    {
        public Exception? CommitError;
        public bool FailRollback;
        public CancellationToken? RollbackToken;
        public int Begins;

        public override ValueTask<DbTransaction> TransactionStartedAsync(DbConnection connection, TransactionEndEventData data,
            DbTransaction result, CancellationToken token = default)
        {
            Begins++;
            return new(result);
        }

        public override ValueTask<InterceptionResult> TransactionCommittingAsync(DbTransaction transaction,
            TransactionEventData data, InterceptionResult result, CancellationToken token = default)
            => throw CommitError ?? new InvalidOperationException("Unexpected commit");

        public override ValueTask<InterceptionResult> TransactionRollingBackAsync(DbTransaction transaction,
            TransactionEventData data, InterceptionResult result, CancellationToken token = default)
        {
            RollbackToken = token;
            if (FailRollback)
                throw new InvalidOperationException("Rollback failed");
            return new(result);
        }
    }

    [Theory, Trait("SQLite limitations", Limits)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CommitFaultIsUncertainAndNeverRetried(bool cancel)
    {
        var faults = new Faults { CommitError = cancel ? new OperationCanceledException() : new SqliteException("lost", 10) };
        await using var scope = Start(EnableRetries, interceptor: faults).CreateAsyncScope();
        DbConnection? connection = null;
        var result = await Run(scope.ServiceProvider, (db, _, _) =>
        {
            connection = db.Database.GetDbConnection();
            Write(db);
            return Task.FromResult(Success);
        });
        result.Should().BeLeft().Which.Should().BeOfType<TransactionCommitOutcomeUncertainException>()
            .Which.InnerException.Should().BeSameAs(faults.CommitError);
        faults.Begins.Should().Be(1);
        connection!.State.Should().Be(ConnectionState.Closed);
    }

    [Theory, Trait("SQLite limitations", Limits)]
    [InlineData("before")]
    [InlineData("during")]
    [InlineData("rollback")]
    public async Task CancellationAndRollbackFaultsPreserveFailureAndCleanUp(string scenario)
    {
        var faults = new Faults { FailRollback = scenario == "rollback" };
        await using var scope = Start(interceptor: faults).CreateAsyncScope();
        using var cancellation = new CancellationTokenSource();
        if (scenario == "before")
            cancellation.Cancel();
        var result = await Run(scope.ServiceProvider, async (db, _, _) =>
        {
            Write(db);
            await db.SaveChangesAsync();
            if (faults.FailRollback)
                return Failure;
            cancellation.Cancel();
            return Success;
        }, cancellation.Token);
        var error = result.Should().BeLeft().Which;
        if (faults.FailRollback)
            error.Should().BeOfType<AggregateException>().Which.Flatten().InnerExceptions.Select(e => e.Message)
                .Should().Contain(new[] { "Rejected", "Rollback failed" });
        else
            error.Should().BeAssignableTo<OperationCanceledException>();
        faults.Begins.Should().Be(scenario == "before" ? 0 : 1);
        if (scenario != "before")
            faults.RollbackToken.Should().Be(CancellationToken.None);
        var db = scope.ServiceProvider.GetRequiredService<OrdersMessagingDbContext>();
        db.ChangeTracker.Entries().Should().BeEmpty();
        db.Database.CurrentTransaction.Should().BeNull();
        using var read = Read();
        read.Orders.Should().BeEmpty();
    }

    [Fact, Trait("SQLite limitations", Limits)]
    public void MessagingAndCqrsRemainIndependentOfEntityFramework()
    {
        foreach (var assembly in new[] { typeof(IMessage).Assembly, typeof(Command).Assembly })
        {
            assembly.GetReferencedAssemblies().Should().NotContain(a => a.Name!.Contains("EntityFramework"));
            assembly.GetExportedTypes().Should().NotContain(t => t.Name == "TransactionExecutionContext");
        }
    }
}
