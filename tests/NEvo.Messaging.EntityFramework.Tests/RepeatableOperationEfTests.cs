using System.Data;
using System.Data.Common;
using FluentAssertions.LanguageExt;
using LanguageExt;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Commands;
using NEvo.Messaging.EntityFramework.Configurations;
using NEvo.Messaging.EntityFramework.Models;
using NEvo.Messaging.Events;
using NEvo.Messaging.Handling;
using NEvo.Messaging.Operations;
using NEvo.Messaging.Outbox;
using NEvo.Messaging.Transactions;
using NEvo.Transactions;

namespace NEvo.Messaging.EntityFramework.Tests;

public sealed class RepeatableOperationEfTests : IDisposable
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"nevo-ops-ef-{Guid.NewGuid():N}.db");
    private readonly string _otherDbPath = Path.Combine(Path.GetTempPath(), $"nevo-ops-other-{Guid.NewGuid():N}.db");
    private string ConnectionString => $"Data Source={_dbPath};Pooling=False";
    private string OtherConnectionString => $"Data Source={_otherDbPath};Pooling=False";

    public RepeatableOperationEfTests()
    {
        using var db = CreateReadContext();
        db.Database.EnsureCreated();
        using var other = new OtherStoreDbContext(new DbContextOptionsBuilder<OtherStoreDbContext>().UseSqlite(OtherConnectionString).Options);
        other.Database.EnsureCreated();
    }

    public void Dispose()
    {
        if (File.Exists(_dbPath)) File.Delete(_dbPath);
        if (File.Exists(_otherDbPath)) File.Delete(_otherDbPath);
    }

    public sealed class OperationsTestDbContext(DbContextOptions<OperationsTestDbContext> options)
        : DbContext(options), IOperationDbContext, IInboxDbContext, IOutboxDbContext
    {
        public DbSet<BusinessOrder> Orders => Set<BusinessOrder>();
        public DbSet<OperationRow> Operations => Set<OperationRow>();
        public DbSet<InboxProcessedMessage> InboxProcessedMessages => Set<InboxProcessedMessage>();
        public DbSet<InboxProcessedHandler> InboxProcessedHandlers => Set<InboxProcessedHandler>();
        public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<BusinessOrder>(b =>
            {
                b.HasKey(x => x.Id);
                b.Property(x => x.Name).IsRequired();
            });
            modelBuilder.ApplyOperationConfiguration("operations");
            modelBuilder.ApplyInboxConfiguration();
            modelBuilder.ApplyOutboxConfiguration();
        }
    }

    public sealed class OtherStoreDbContext(DbContextOptions<OtherStoreDbContext> options) : DbContext(options)
    {
        public DbSet<BusinessOrder> Orders => Set<BusinessOrder>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<BusinessOrder>(b =>
            {
                b.HasKey(x => x.Id);
                b.Property(x => x.Name).IsRequired();
            });
        }
    }

    public sealed record SavedOrder(Guid OrderId, string Name);
    public sealed record CreateRepeatableOrder(Guid OperationId, string Name) : Command<SavedOrder>, IRepeatableMessage;
    public sealed record DeleteRepeatableOrder(Guid OperationId, Guid OrderId) : Command, IRepeatableMessage;

    [Transactional(TransactionPropagation.Suppress)]
    public sealed record SuppressedRepeatableOrder(Guid OperationId, string Name) : Command<SavedOrder>, IRepeatableMessage;

    [Transactional(TransactionPropagation.Required, StoreKey = "other")]
    public sealed record WrongStoreRepeatableOrder(Guid OperationId, string Name) : Command<SavedOrder>, IRepeatableMessage;

    public sealed record OrdinaryInboxCommand(string Name) : Command;

    private sealed class ManualTimeProvider(DateTimeOffset now) : TimeProvider
    {
        private DateTimeOffset _now = now;
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan delta) => _now += delta;
    }

    private sealed class StubCaller(string caller = "user:ef") : IOperationCaller
    {
        public Either<Exception, string> Identify(IMessageHandler handler, IMessage message, IMessageContext context)
            => caller;
    }

    private sealed class Behavior
    {
        public int HandlerCalls { get; set; }
        public Func<CreateRepeatableOrder, OperationsTestDbContext, Either<Exception, SavedOrder>>? OnCreate { get; set; }
    }

    private sealed class CreateRepeatableOrderHandler(OperationsTestDbContext db, Behavior behavior)
        : ICommandHandler<CreateRepeatableOrder, SavedOrder>
    {
        public async Task<Either<Exception, SavedOrder>> HandleAsync(
            CreateRepeatableOrder command, IMessageContext context, CancellationToken cancellationToken)
        {
            behavior.HandlerCalls++;
            if (behavior.OnCreate is not null)
            {
                return behavior.OnCreate(command, db);
            }

            var id = Guid.NewGuid();
            db.Orders.Add(new BusinessOrder { Id = id, Name = command.Name });
            await db.SaveChangesAsync(cancellationToken);
            return new SavedOrder(id, command.Name);
        }
    }

    private sealed class DeleteRepeatableOrderHandler(OperationsTestDbContext db, Behavior behavior)
        : ICommandHandler<DeleteRepeatableOrder>
    {
        public async Task<Either<Exception, Unit>> HandleAsync(
            DeleteRepeatableOrder command, IMessageContext context, CancellationToken cancellationToken)
        {
            behavior.HandlerCalls++;
            var existing = await db.Orders.FindAsync([command.OrderId], cancellationToken);
            if (existing is not null)
            {
                db.Orders.Remove(existing);
                await db.SaveChangesAsync(cancellationToken);
            }

            return Unit.Default;
        }
    }

    private sealed class SuppressedRepeatableOrderHandler(Behavior behavior)
        : ICommandHandler<SuppressedRepeatableOrder, SavedOrder>
    {
        public Task<Either<Exception, SavedOrder>> HandleAsync(
            SuppressedRepeatableOrder command, IMessageContext context, CancellationToken cancellationToken)
        {
            behavior.HandlerCalls++;
            return Task.FromResult<Either<Exception, SavedOrder>>(new SavedOrder(Guid.NewGuid(), command.Name));
        }
    }

    private sealed class WrongStoreRepeatableOrderHandler(OtherStoreDbContext db, Behavior behavior)
        : ICommandHandler<WrongStoreRepeatableOrder, SavedOrder>
    {
        public async Task<Either<Exception, SavedOrder>> HandleAsync(
            WrongStoreRepeatableOrder command, IMessageContext context, CancellationToken cancellationToken)
        {
            behavior.HandlerCalls++;
            var id = Guid.NewGuid();
            db.Orders.Add(new BusinessOrder { Id = id, Name = command.Name });
            await db.SaveChangesAsync(cancellationToken);
            return new SavedOrder(id, command.Name);
        }
    }

    private sealed class OrdinaryInboxCommandHandler(OperationsTestDbContext db, Behavior behavior)
        : ICommandHandler<OrdinaryInboxCommand>
    {
        public async Task<Either<Exception, Unit>> HandleAsync(
            OrdinaryInboxCommand command, IMessageContext context, CancellationToken cancellationToken)
        {
            behavior.HandlerCalls++;
            db.Orders.Add(new BusinessOrder { Id = Guid.NewGuid(), Name = command.Name });
            await db.SaveChangesAsync(cancellationToken);
            return Unit.Default;
        }
    }

    private sealed class CommitFailureInterceptor : DbTransactionInterceptor
    {
        public bool FailAfterCommit { get; set; }
        public bool FailBeforeCommit { get; set; }

        public override InterceptionResult TransactionCommitting(DbTransaction transaction, TransactionEventData eventData, InterceptionResult result)
        {
            if (FailBeforeCommit)
            {
                FailBeforeCommit = false;
                throw new InvalidOperationException("Simulated connection drop before commit.");
            }

            return base.TransactionCommitting(transaction, eventData, result);
        }

        public override ValueTask<InterceptionResult> TransactionCommittingAsync(
            DbTransaction transaction, TransactionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default)
        {
            if (FailBeforeCommit)
            {
                FailBeforeCommit = false;
                throw new InvalidOperationException("Simulated connection drop before commit.");
            }

            return base.TransactionCommittingAsync(transaction, eventData, result, cancellationToken);
        }

        public override void TransactionCommitted(DbTransaction transaction, TransactionEndEventData eventData)
        {
            if (FailAfterCommit)
            {
                FailAfterCommit = false;
                throw new InvalidOperationException("Simulated lost commit response.");
            }
        }

        public override Task TransactionCommittedAsync(
            DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default)
        {
            if (FailAfterCommit)
            {
                FailAfterCommit = false;
                throw new InvalidOperationException("Simulated lost commit response.");
            }

            return Task.CompletedTask;
        }
    }

    private OperationsTestDbContext CreateReadContext() =>
        new(new DbContextOptionsBuilder<OperationsTestDbContext>().UseSqlite(ConnectionString).Options);

    private (ServiceProvider Provider, Behavior Behavior, ManualTimeProvider Clock, CommitFailureInterceptor Interceptor) BuildProvider(
        bool includeInbox = false,
        bool includeOtherStore = false)
    {
        var behavior = new Behavior();
        var clock = new ManualTimeProvider(new DateTimeOffset(2027, 1, 1, 12, 0, 0, TimeSpan.Zero));
        var interceptor = new CommitFailureInterceptor();

        var services = new ServiceCollection();
        services.AddSingleton<ILogger<MessageHandlerAdapter>>(NullLogger<MessageHandlerAdapter>.Instance);
        services.AddSingleton<TimeProvider>(clock);
        services.AddSingleton(behavior);
        services.AddSingleton<IOperationCaller>(new StubCaller());
        services.AddMessages();
        services.AddCommands();
        services.AddDbContext<OperationsTestDbContext>(o => o.UseSqlite(ConnectionString).AddInterceptors(interceptor));
        services.AddEntityFrameworkTransactions(b =>
        {
            b.AddDbContext<OperationsTestDbContext>();
            if (includeOtherStore)
            {
                b.AddDbContext<OtherStoreDbContext>("other");
            }
        });
        if (includeOtherStore)
        {
            services.AddDbContext<OtherStoreDbContext>(o => o.UseSqlite(OtherConnectionString));
        }

        services.AddTransactionalMessaging();
        services.AddOperations();
        services.AddEntityFrameworkOperations<OperationsTestDbContext>();

        if (includeInbox)
        {
            services.AddInbox(o => o.EnableMessageLevel = true);
            services.AddEntityFrameworkInbox<OperationsTestDbContext>();
            services.AddOutbox();
            services.AddEntityFrameworkOutbox<OperationsTestDbContext>();
        }

        services.Configure<MessageHandlerExtractorConfiguration>(o =>
        {
            o.Handlers.Add(typeof(CreateRepeatableOrderHandler));
            o.Handlers.Add(typeof(DeleteRepeatableOrderHandler));
            o.Handlers.Add(typeof(SuppressedRepeatableOrderHandler));
            o.Handlers.Add(typeof(WrongStoreRepeatableOrderHandler));
            o.Handlers.Add(typeof(OrdinaryInboxCommandHandler));
        });

        return (services.BuildServiceProvider(), behavior, clock, interceptor);
    }

    private static async Task<Either<Exception, TResult>> DispatchAsync<TResult>(ServiceProvider provider, Command<TResult> command)
    {
        provider.GetRequiredService<IMessageContextAccessor>().MessageContext = null;
        await using var scope = provider.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ICommandDispatcher>().DispatchAsync(command, CancellationToken.None);
    }

    private static async Task<Either<Exception, Unit>> DispatchAsync(ServiceProvider provider, Command command)
    {
        provider.GetRequiredService<IMessageContextAccessor>().MessageContext = null;
        await using var scope = provider.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ICommandDispatcher>().DispatchAsync(command, CancellationToken.None);
    }

    [Fact]
    public async Task DispatchAsync_RepeatableCommandWithResult_CommitsOrderAndOperationTogetherAndReplays()
    {
        // Arrange
        var (provider, behavior, clock, _) = BuildProvider();
        await using var _ = provider;
        var opId = Guid.CreateVersion7(clock.GetUtcNow());

        // Act
        var first = await DispatchAsync(provider, new CreateRepeatableOrder(opId, "Order-1"));
        var second = await DispatchAsync(provider, new CreateRepeatableOrder(opId, "Order-1"));

        // Assert
        var saved = first.Should().BeRight().Subject;
        second.Should().BeRight().Which.Should().Be(saved);
        behavior.HandlerCalls.Should().Be(1);

        await using var readDb = CreateReadContext();
        (await readDb.Orders.CountAsync()).Should().Be(1);
        (await readDb.Operations.CountAsync()).Should().Be(1);
    }

    [Fact]
    public async Task DispatchAsync_NonFinalFailure_RollsBackOrderAndLeavesNoOperationRow()
    {
        // Arrange
        var (provider, behavior, clock, _) = BuildProvider();
        await using var _ = provider;
        var opId = Guid.CreateVersion7(clock.GetUtcNow());
        behavior.OnCreate = (cmd, db) =>
        {
            db.Orders.Add(new BusinessOrder { Id = Guid.NewGuid(), Name = cmd.Name });
            db.SaveChanges();
            return new ResourceNotFoundException("Missing prerequisite");
        };

        // Act
        var first = await DispatchAsync(provider, new CreateRepeatableOrder(opId, "Order-Fail"));
        behavior.OnCreate = null;
        var second = await DispatchAsync(provider, new CreateRepeatableOrder(opId, "Order-Retry"));

        // Assert
        first.Should().BeLeft().Which.Should().BeOfType<ResourceNotFoundException>();
        second.Should().BeRight().Which.Name.Should().Be("Order-Retry");
        behavior.HandlerCalls.Should().Be(2);

        await using var readDb = CreateReadContext();
        var orders = await readDb.Orders.ToListAsync();
        orders.Should().ContainSingle(o => o.Name == "Order-Retry");
        (await readDb.Operations.CountAsync()).Should().Be(1);
    }

    [Fact]
    public async Task DispatchAsync_FinalRefusal_RollsBackOrderStoresRefusalSeparatelyAndReplays()
    {
        // Arrange
        var (provider, behavior, clock, _) = BuildProvider();
        await using var _ = provider;
        var opId = Guid.CreateVersion7(clock.GetUtcNow());
        behavior.OnCreate = (cmd, db) =>
        {
            db.Orders.Add(new BusinessOrder { Id = Guid.NewGuid(), Name = cmd.Name });
            db.SaveChanges();
            return new MessageRefusedException("order.rejected", "Rejected by rule");
        };

        // Act
        var first = await DispatchAsync(provider, new CreateRepeatableOrder(opId, "Order-Bad"));
        behavior.OnCreate = null;
        var second = await DispatchAsync(provider, new CreateRepeatableOrder(opId, "Order-Bad"));

        // Assert
        first.Should().BeLeft().Which.Should().BeOfType<MessageRefusedException>()
            .Which.Code.Should().Be("order.rejected");
        second.Should().BeLeft().Which.Should().BeOfType<MessageRefusedException>()
            .Which.Code.Should().Be("order.rejected");
        behavior.HandlerCalls.Should().Be(1);

        await using var readDb = CreateReadContext();
        (await readDb.Orders.CountAsync()).Should().Be(0);
        (await readDb.Operations.CountAsync()).Should().Be(1);
    }

    [Fact]
    public async Task DispatchAsync_MissingSharedTransaction_ReturnsTransactionGuaranteeException()
    {
        // Arrange
        var (provider, behavior, clock, _) = BuildProvider();
        await using var _ = provider;
        var opId = Guid.CreateVersion7(clock.GetUtcNow());

        // Act
        var result = await DispatchAsync(provider, new SuppressedRepeatableOrder(opId, "NoTx"));

        // Assert
        result.Should().BeLeft().Which.Should().BeOfType<TransactionGuaranteeException>();
        behavior.HandlerCalls.Should().Be(0);
    }

    [Fact]
    public async Task DispatchAsync_WrongTransactionStore_ReturnsTransactionGuaranteeExceptionWithoutRunningHandler()
    {
        // Arrange
        var (provider, behavior, clock, _) = BuildProvider(includeOtherStore: true);
        await using var _ = provider;
        var opId = Guid.CreateVersion7(clock.GetUtcNow());

        // Act
        var result = await DispatchAsync(provider, new WrongStoreRepeatableOrder(opId, "WrongStore"));

        // Assert
        result.Should().BeLeft().Which.Should().BeOfType<TransactionGuaranteeException>();
        behavior.HandlerCalls.Should().Be(0);
    }

    [Fact]
    public async Task DispatchAsync_LostCommitResponseAfterCommit_NextTryReplaysCommittedResult()
    {
        // Arrange
        var (provider, behavior, clock, interceptor) = BuildProvider();
        await using var _ = provider;
        var opId = Guid.CreateVersion7(clock.GetUtcNow());
        interceptor.FailAfterCommit = true;

        // Act
        var first = await DispatchAsync(provider, new CreateRepeatableOrder(opId, "Lost-After-Commit"));
        var second = await DispatchAsync(provider, new CreateRepeatableOrder(opId, "Lost-After-Commit"));

        // Assert
        first.Should().BeLeft().Which.Should().BeOfType<TransactionCommitOutcomeUncertainException>();
        second.Should().BeRight().Which.Name.Should().Be("Lost-After-Commit");
        behavior.HandlerCalls.Should().Be(1);

        await using var readDb = CreateReadContext();
        (await readDb.Orders.CountAsync()).Should().Be(1);
    }

    [Fact]
    public async Task DispatchAsync_LostCommitResponseBeforeCommit_NextTryExecutesOnce()
    {
        // Arrange
        var (provider, behavior, clock, interceptor) = BuildProvider();
        await using var _ = provider;
        var opId = Guid.CreateVersion7(clock.GetUtcNow());
        interceptor.FailBeforeCommit = true;

        // Act
        var first = await DispatchAsync(provider, new CreateRepeatableOrder(opId, "Lost-Before-Commit"));
        var second = await DispatchAsync(provider, new CreateRepeatableOrder(opId, "Lost-Before-Commit"));

        // Assert
        first.Should().BeLeft();
        second.Should().BeRight().Which.Name.Should().Be("Lost-Before-Commit");
        behavior.HandlerCalls.Should().Be(2);

        await using var readDb = CreateReadContext();
        (await readDb.Orders.CountAsync()).Should().Be(1);
    }

    [Fact]
    public async Task CleanupHostedService_WithRetentionGraceAndBatchBoundary_DeletesOnlyExpiredPastGraceInBatches()
    {
        // Arrange
        var (provider, _, clock, _) = BuildProvider();
        await using var _ = provider;
        var now = clock.GetUtcNow();

        await using (var seedDb = CreateReadContext())
        {
            // 505 rows expired more than 1 hour ago (tests > 500 batch boundary)
            for (var i = 0; i < 505; i++)
            {
                seedDb.Operations.Add(new OperationRow
                {
                    Caller = "user:cleanup",
                    OperationId = Guid.CreateVersion7(now.AddDays(-8)),
                    Fingerprint = "fp",
                    ExpiresAt = now.AddHours(-2).AddSeconds(-i)
                });
            }

            // 2 rows expired 30 minutes ago (within 1-hour grace window — must NOT be removed yet)
            for (var i = 0; i < 2; i++)
            {
                seedDb.Operations.Add(new OperationRow
                {
                    Caller = "user:grace",
                    OperationId = Guid.CreateVersion7(now.AddDays(-7)),
                    Fingerprint = "fp",
                    ExpiresAt = now.AddMinutes(-30)
                });
            }

            // 3 active rows
            for (var i = 0; i < 3; i++)
            {
                seedDb.Operations.Add(new OperationRow
                {
                    Caller = "user:active",
                    OperationId = Guid.CreateVersion7(now),
                    Fingerprint = "fp",
                    ExpiresAt = now.AddDays(7)
                });
            }

            await seedDb.SaveChangesAsync();
        }

        var cleaner = provider.GetServices<IHostedService>().OfType<OperationCleanupHostedService>().Single();

        // Act
        var removedFirstPass = await cleaner.CleanOnceAsync(CancellationToken.None);
        clock.Advance(TimeSpan.FromHours(1));
        var removedSecondPass = await cleaner.CleanOnceAsync(CancellationToken.None);

        // Assert
        removedFirstPass.Should().Be(505);
        removedSecondPass.Should().Be(2);

        await using var readDb = CreateReadContext();
        (await readDb.Operations.CountAsync()).Should().Be(3);
    }

    [Fact]
    public async Task DispatchAsync_InboxAndOutboxWithOperationsRegistered_RemainUnaffected()
    {
        // Arrange
        var (provider, behavior, _, _) = BuildProvider(includeInbox: true);
        await using var _ = provider;
        var cmd = new OrdinaryInboxCommand("via-inbox");

        // Act: dispatch the exact same Message.Id twice -> inbox deduplicates it
        var first = await DispatchAsync(provider, cmd);
        var second = await DispatchAsync(provider, cmd);

        // Assert
        first.Should().BeRight();
        second.Should().BeRight();
        behavior.HandlerCalls.Should().Be(1);

        await using var readDb = CreateReadContext();
        (await readDb.Orders.CountAsync()).Should().Be(1);
        (await readDb.InboxProcessedMessages.CountAsync()).Should().Be(1);
        (await readDb.Operations.CountAsync()).Should().Be(0);
    }
}
