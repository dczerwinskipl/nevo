using LanguageExt;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.ValueGeneration;
using Microsoft.Extensions.DependencyInjection;
using NEvo.EntityFramework.Transactions;
using NEvo.Messaging.Context;
using NEvo.Messaging.EntityFramework.Configurations;
using NEvo.Messaging.EntityFramework.Models;
using NEvo.Messaging.Transactions;
using NEvo.Messaging.Transporting;
using NEvo.Transactions;
using NEvo.Transactions.Extensibility;

namespace NEvo.Messaging.EntityFramework.Tests;

public sealed class BusinessOrder
{
    public Guid Id { get; set; }
    public string Name { get; set; } = "";
}

/// <summary>Business state, inbox and outbox in one DbContext (the atomic single-DbContext setup).</summary>
public class OrdersMessagingDbContext : DbContext, IInboxDbContext, IOutboxDbContext
{
    public OrdersMessagingDbContext(DbContextOptions<OrdersMessagingDbContext> options) : base(options) { }

    protected OrdersMessagingDbContext(DbContextOptions options) : base(options) { }

    public DbSet<BusinessOrder> Orders => Set<BusinessOrder>();
    public DbSet<InboxProcessedMessage> InboxProcessedMessages => Set<InboxProcessedMessage>();
    public DbSet<InboxProcessedHandler> InboxProcessedHandlers => Set<InboxProcessedHandler>();
    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<BusinessOrder>().ToTable("Orders");
        modelBuilder.ApplyInboxConfiguration();
        modelBuilder.ApplyOutboxConfiguration();
        // SQLite only auto-increments primary keys, so the test model generates Order on the client.
        modelBuilder.Entity<OutboxMessage>().Property(x => x.Order).HasValueGenerator<OrderValueGenerator>();
    }

    private sealed class OrderValueGenerator : ValueGenerator<long>
    {
        private static long _current;

        public override bool GeneratesTemporaryValues => false;

        public override long Next(EntityEntry entry) => Interlocked.Increment(ref _current);
    }
}

/// <summary>A second DbContext type with its own DbConnection: it can never join the orders transaction.</summary>
public sealed class DetachedMessagingDbContext(DbContextOptions<DetachedMessagingDbContext> options) : OrdersMessagingDbContext(options);

public sealed class TransactionalInboxOutboxTests : IDisposable
{
    private readonly SqliteConnection _keeper;
    private readonly string _connectionString = $"Data Source=file:{Guid.NewGuid():N}?mode=memory&cache=shared";

    public TransactionalInboxOutboxTests()
    {
        _keeper = new SqliteConnection(_connectionString);
        _keeper.Open();
        using var context = new OrdersMessagingDbContext(new DbContextOptionsBuilder<OrdersMessagingDbContext>().UseSqlite(_keeper).Options);
        context.Database.EnsureCreated();
    }

    public void Dispose() => _keeper.Dispose();

    [Fact]
    public async Task BusinessInboxAndOutbox_CommitAtomically()
    {
        await using var provider = Build();
        await using var scope = provider.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var message = new StubMessage(Guid.NewGuid());
        var envelope = Envelope();

        var result = await sp.GetRequiredService<ITransactionProvider>().ExecuteInTransactionAsync(new TransactionOptions(), async (_, ct) =>
        {
            sp.GetRequiredService<OrdersMessagingDbContext>().Orders.Add(new BusinessOrder { Id = Guid.NewGuid(), Name = "o" });
            var saved = await sp.GetRequiredService<IMessageOutbox>().SaveMessageAsync(envelope, ct);
            var registered = await sp.GetRequiredService<IMessageInbox>().RegisterProcessedAsync(message, Context(sp), ct);
            return saved.Bind(_ => registered);
        });

        result.ExpectRight();
        Count("Orders").Should().Be(1);
        Count("InboxProcessedMessages").Should().Be(1);
        Count("OutboxMessages").Should().Be(1);
    }

    [Fact]
    public async Task BusinessInboxAndOutbox_RollBackTogether()
    {
        await using var provider = Build();
        await using var scope = provider.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var boom = new InvalidOperationException("boom");

        var result = await sp.GetRequiredService<ITransactionProvider>().ExecuteInTransactionAsync(new TransactionOptions(), async (_, ct) =>
        {
            sp.GetRequiredService<OrdersMessagingDbContext>().Orders.Add(new BusinessOrder { Id = Guid.NewGuid(), Name = "o" });
            (await sp.GetRequiredService<IMessageOutbox>().SaveMessageAsync(Envelope(), ct)).ExpectRight();
            (await sp.GetRequiredService<IMessageInbox>().RegisterProcessedAsync(new StubMessage(Guid.NewGuid()), Context(sp), ct)).ExpectRight();
            return Either<Exception, Unit>.Left(boom);
        });

        result.ExpectLeft().Should().BeSameAs(boom);
        Count("Orders").Should().Be(0);
        Count("InboxProcessedMessages").Should().Be(0);
        Count("OutboxMessages").Should().Be(0);
    }

    [Fact]
    public async Task Outbox_InsideTransaction_StagesUntilCheckpoint_AndInboxFlushesImmediately()
    {
        await using var provider = Build();
        await using var scope = provider.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var db = sp.GetRequiredService<OrdersMessagingDbContext>();

        await sp.GetRequiredService<ITransactionProvider>().ExecuteInTransactionAsync(new TransactionOptions(), async (_, ct) =>
        {
            (await sp.GetRequiredService<IMessageOutbox>().SaveMessageAsync(Envelope(), ct)).ExpectRight();
            db.ChangeTracker.Entries<OutboxMessage>().Should().ContainSingle().Which.State.Should().Be(EntityState.Added);

            (await sp.GetRequiredService<IMessageInbox>().RegisterProcessedAsync(new StubMessage(Guid.NewGuid()), Context(sp), ct)).ExpectRight();
            db.ChangeTracker.Entries<InboxProcessedMessage>().Should().ContainSingle().Which.State.Should().Be(EntityState.Unchanged);
            return Either<Exception, Unit>.Right(Unit.Default);
        });

        Count("OutboxMessages").Should().Be(1);
    }

    [Fact]
    public async Task DuplicateInboxRace_ReturnsDuplicateException_AndRollsBackBusinessWrites()
    {
        await using var provider = Build();
        var message = new StubMessage(Guid.NewGuid());
        var handler = new StubHandler("handler-1");

        // The winning delivery committed first.
        await using (var winner = provider.CreateAsyncScope())
        {
            var inbox = winner.ServiceProvider.GetRequiredService<IMessageInbox>();
            (await inbox.RegisterProcessedAsync(message, Context(winner.ServiceProvider))).ExpectRight();
            (await inbox.RegisterProcessedAsync(handler, message, Context(winner.ServiceProvider))).ExpectRight();
        }

        // The losing delivery passed the check before the winner committed and now registers inside its own transaction.
        foreach (var handlerLevel in new[] { false, true })
        {
            await using var loser = provider.CreateAsyncScope();
            var sp = loser.ServiceProvider;
            Either<Exception, Unit> registration = Unit.Default;
            ITransactionBoundary? boundary = null;

            var result = await sp.GetRequiredService<ITransactionProvider>().ExecuteInTransactionAsync(new TransactionOptions(), async (tx, ct) =>
            {
                boundary = tx;
                sp.GetRequiredService<OrdersMessagingDbContext>().Orders.Add(new BusinessOrder { Id = Guid.NewGuid(), Name = "duplicate" });
                (await sp.GetRequiredService<IMessageOutbox>().SaveMessageAsync(Envelope(), ct)).ExpectRight();
                var inbox = sp.GetRequiredService<IMessageInbox>();
                registration = handlerLevel
                    ? await inbox.RegisterProcessedAsync(handler, message, Context(sp), ct)
                    : await inbox.RegisterProcessedAsync(message, Context(sp), ct);
                return Either<Exception, Unit>.Right(Unit.Default); // even a swallowed duplicate must not commit
            });

            var duplicate = registration.ExpectLeft().Should().BeOfType<DuplicateMessageProcessingException>().Subject;
            duplicate.MessageId.Should().Be(message.Id);
            duplicate.HandlerKey.Should().Be(handlerLevel ? "handler-1" : null);
            duplicate.InnerException.Should().BeAssignableTo<DbUpdateException>();
            boundary!.IsRollbackOnly.Should().BeTrue();
            result.ExpectLeft().Should().BeOfType<TransactionAbortedException>().Which.InnerException.Should().BeSameAs(duplicate);
        }

        Count("Orders").Should().Be(0);
        Count("OutboxMessages").Should().Be(0);
        Count("InboxProcessedMessages").Should().Be(1);
        Count("InboxProcessedHandlers").Should().Be(1);
    }

    [Fact]
    public async Task DuplicateInbox_WithoutTransaction_ReturnsDuplicateException()
    {
        await using var provider = Build();
        var message = new StubMessage(Guid.NewGuid());
        await using var scope = provider.CreateAsyncScope();
        var inbox = scope.ServiceProvider.GetRequiredService<IMessageInbox>();
        (await inbox.RegisterProcessedAsync(message, Context(scope.ServiceProvider))).ExpectRight();

        await using var other = provider.CreateAsyncScope();
        var second = await other.ServiceProvider.GetRequiredService<IMessageInbox>().RegisterProcessedAsync(message, Context(other.ServiceProvider));

        second.ExpectLeft().Should().BeOfType<DuplicateMessageProcessingException>();
        other.ServiceProvider.GetRequiredService<OrdersMessagingDbContext>().ChangeTracker.HasChanges().Should().BeFalse();
    }

    [Fact]
    public async Task MismatchedInboxContext_IsRejected_AndRollsBack()
    {
        await using var provider = Build(mismatched: true);
        await using var scope = provider.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        Either<Exception, bool> check = false;
        Either<Exception, Unit> registration = Unit.Default;

        var result = await sp.GetRequiredService<ITransactionProvider>().ExecuteInTransactionAsync(new TransactionOptions(), async (_, ct) =>
        {
            sp.GetRequiredService<OrdersMessagingDbContext>().Orders.Add(new BusinessOrder { Id = Guid.NewGuid(), Name = "o" });
            var inbox = sp.GetRequiredService<IMessageInbox>();
            check = await inbox.IsAlreadyProcessedAsync(new StubMessage(Guid.NewGuid()), Context(sp), ct);
            registration = await inbox.RegisterProcessedAsync(new StubMessage(Guid.NewGuid()), Context(sp), ct);
            return Either<Exception, Unit>.Right(Unit.Default);
        });

        check.ExpectLeft().Should().BeOfType<TransactionGuaranteeException>();
        registration.ExpectLeft().Should().BeOfType<TransactionGuaranteeException>();
        result.ExpectLeft().Should().BeOfType<TransactionAbortedException>();
        Count("Orders").Should().Be(0);
        Count("InboxProcessedMessages").Should().Be(0);
    }

    [Fact]
    public async Task MismatchedOutboxContext_IsRejected_AndRollsBack()
    {
        await using var provider = Build(mismatched: true);
        await using var scope = provider.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        Either<Exception, Unit> saved = Unit.Default;

        var result = await sp.GetRequiredService<ITransactionProvider>().ExecuteInTransactionAsync(new TransactionOptions(), async (_, ct) =>
        {
            sp.GetRequiredService<OrdersMessagingDbContext>().Orders.Add(new BusinessOrder { Id = Guid.NewGuid(), Name = "o" });
            saved = await sp.GetRequiredService<IMessageOutbox>().SaveMessageAsync(Envelope(), ct);
            return Either<Exception, Unit>.Right(Unit.Default);
        });

        saved.ExpectLeft().Should().BeOfType<TransactionGuaranteeException>();
        result.ExpectLeft().Should().BeOfType<TransactionAbortedException>()
            .Which.InnerException.Should().BeOfType<TransactionGuaranteeException>();
        Count("Orders").Should().Be(0);
        Count("OutboxMessages").Should().Be(0);
    }

    [Fact]
    public async Task Outbox_WithoutTransaction_FlushesImmediately()
    {
        await using var provider = Build();
        await using var scope = provider.CreateAsyncScope();

        (await scope.ServiceProvider.GetRequiredService<IMessageOutbox>().SaveMessageAsync(Envelope())).ExpectRight();

        Count("OutboxMessages").Should().Be(1);
    }

    [Fact]
    public async Task AddEntityFrameworkMessageTransactions_IsAdditive()
    {
        var services = new ServiceCollection();
        services.AddDbContext<OrdersMessagingDbContext>(o => o.UseSqlite(_connectionString));
        services.AddDbContext<DetachedMessagingDbContext>(o => o.UseSqlite(_connectionString));
        services.AddEntityFrameworkMessageTransactions<OrdersMessagingDbContext>("Orders");
        services.AddEntityFrameworkMessageTransactions(ef => ef.AddDbContext<DetachedMessagingDbContext>("Analytics"));
        services.AddEntityFrameworkMessageTransactions();

        services.Count(d => d.ServiceType == typeof(ITransactionProvider)).Should().Be(1);
        services.Count(d => d.ServiceType == typeof(IEfTransactionCoordinator)).Should().Be(1);

        await using var provider = services.BuildServiceProvider();
        foreach (var (storeKey, contextType) in new[] { ("Orders", typeof(OrdersMessagingDbContext)), ("Analytics", typeof(DetachedMessagingDbContext)) })
        {
            await using var scope = provider.CreateAsyncScope();
            var sp = scope.ServiceProvider;
            sp.GetRequiredService<ITransactionProvider>().Should().BeOfType<EfTransactionProvider>();

            var result = await sp.GetRequiredService<ITransactionProvider>().ExecuteInTransactionAsync(new TransactionOptions(StoreKey: storeKey), (_, _) =>
            {
                ((OrdersMessagingDbContext)sp.GetRequiredService(contextType)).Orders.Add(new BusinessOrder { Id = Guid.NewGuid(), Name = storeKey });
                return Task.FromResult(Either<Exception, Unit>.Right(Unit.Default));
            });

            result.ExpectRight();
        }

        Count("Orders").Should().Be(2);
    }

    [Fact]
    public async Task AddEntityFrameworkMessageTransactions_KeepsCustomProvider()
    {
        var custom = new EfTransactionProvider(new NoopCoordinator());
        var services = new ServiceCollection();
        services.AddDbContext<OrdersMessagingDbContext>(o => o.UseSqlite(_connectionString));
        services.AddScoped<ITransactionProvider>(_ => custom);
        services.AddEntityFrameworkMessageTransactions<OrdersMessagingDbContext>();

        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ITransactionProvider>().Should().BeSameAs(custom);
    }

    [Fact]
    public async Task UnknownStore_IsMappedToTransactionConfigurationException()
    {
        await using var provider = Build();
        await using var scope = provider.CreateAsyncScope();

        var result = await scope.ServiceProvider.GetRequiredService<ITransactionProvider>()
            .ExecuteInTransactionAsync(new TransactionOptions(StoreKey: "missing"), (_, _) => Task.FromResult(Either<Exception, Unit>.Right(Unit.Default)));

        result.ExpectLeft().Should().BeOfType<TransactionConfigurationException>();
    }

    private ServiceProvider Build(bool mismatched = false)
    {
        var services = new ServiceCollection();
        services.AddDbContext<OrdersMessagingDbContext>(o => o.UseSqlite(_connectionString));
        services.AddEntityFrameworkMessageTransactions<OrdersMessagingDbContext>();
        if (mismatched)
        {
            services.AddDbContext<DetachedMessagingDbContext>(o => o.UseSqlite(_connectionString));
            services.AddEntityFrameworkInbox<DetachedMessagingDbContext>();
            services.AddEntityFrameworkOutbox<DetachedMessagingDbContext>();
        }
        else
        {
            services.AddEntityFrameworkInbox<OrdersMessagingDbContext>();
            services.AddEntityFrameworkOutbox<OrdersMessagingDbContext>();
        }

        return services.BuildServiceProvider();
    }

    private int Count(string table)
    {
        using var command = _keeper.CreateCommand();
        command.CommandText = $"SELECT COUNT(*) FROM \"{table}\"";
        return Convert.ToInt32(command.ExecuteScalar());
    }

    private static MessageContext Context(IServiceProvider sp) => new(new Dictionary<string, string>(), sp);

    private static MessageEnvelopeDto Envelope() =>
        new(Guid.NewGuid(), "type", "payload", new MessageContextHeaders { ["CorrelationId"] = "c-1" }, null);

    private sealed record StubMessage(Guid MessageId) : IMessage
    {
        public Guid Id => MessageId;
        public DateTime CreatedAt => DateTime.UtcNow;
    }

    private sealed class StubHandler(string key) : NEvo.Messaging.Handling.IMessageHandler
    {
        public NEvo.Messaging.Handling.MessageHandlerDescription HandlerDescription { get; } = new(key, typeof(object), typeof(IMessage), null);

        public Task<Either<Exception, object>> HandleAsync(IMessage message, IMessageContext context, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    private sealed class NoopCoordinator : IEfTransactionCoordinator
    {
        public IEfTransaction? CurrentTransaction => null;

        public Task<Either<Exception, TResult>> ExecuteInTransactionAsync<TResult>(EfTransactionOptions options, Func<IEfTransaction, CancellationToken, Task<Either<Exception, TResult>>> action, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<Either<Exception, Unit>> ExecuteInTransactionAsync(EfTransactionOptions options, Func<IEfTransaction, CancellationToken, Task<Either<Exception, Unit>>> action, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public void EnlistDbContext(DbContext dbContext, string? storeKey = null) => throw new NotSupportedException();

        public void EnsureEnlisted(DbContext dbContext, string? storeKey = null) => throw new NotSupportedException();

        public bool IsTransientFailure(Exception exception, EfTransactionCompletionState completionState) => false;
    }
}
