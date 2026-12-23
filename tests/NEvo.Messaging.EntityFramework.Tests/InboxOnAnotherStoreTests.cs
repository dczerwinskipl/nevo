using LanguageExt;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NEvo.EntityFramework.Transactions;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Commands;
using NEvo.Messaging.Handling;
using NEvo.Messaging.Handling.Middleware;
using NEvo.Messaging.Transporting;
using NEvo.Transactions;
using NEvo.Transactions.Extensibility;

namespace NEvo.Messaging.EntityFramework.Tests;

/// <summary>
/// I1 and I2 (architecture §7g, DEC-35): the EF inbox next to a transaction on another connection. The handler writes to
/// <see cref="OrdersMessagingDbContext"/> (the default store); the inbox is on <see cref="DetachedMessagingDbContext"/>.
/// </summary>
public sealed class InboxOnAnotherStoreTests : IDisposable
{
    private const string OtherStore = "other";

    private readonly SqliteConnection _orders = Database();
    private readonly SqliteConnection _other = Database();

    public void Dispose()
    {
        _orders.Dispose();
        _other.Dispose();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Row3_ADeliveryCommitsWithoutAnInboxRow_AndASecondDeliveryRunsAgain(bool handlerLevel)
    {
        await using var provider = Build(OtherStore, handlerLevel: handlerLevel);
        var command = new PlaceOrder();

        (await DispatchAsync(provider, command)).ExpectRight();
        (await DispatchAsync(provider, command)).ExpectRight();

        Count(_orders, "Orders").Should().Be(2, "a message on another connection is not deduplicated");
        foreach (var database in new[] { _orders, _other })
            InboxRows(database).Should().Be(0);
    }

    [Fact]
    public async Task Row3_AppliesToAContextOnTheSharedConnectionOfAnotherStore()
    {
        await using var provider = Build(OtherStore, handlerLevel: true, sharedConnection: true);

        (await DispatchAsync(provider, new PlaceOrder())).ExpectRight();

        Count(_orders, "Orders").Should().Be(1);
        InboxRows(_other).Should().Be(0);
    }

    [Fact]
    public async Task Row3_TheInboxNeitherFlushesItsContextNorMarksTheTransaction()
    {
        await using var provider = Build(OtherStore);
        await using var scope = provider.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var pending = sp.GetRequiredService<DetachedMessagingDbContext>();
        var inbox = sp.GetRequiredService<IMessageInbox>();
        var (message, handler, context) = (new PlaceOrder(), new StubHandler(), Context(sp));

        var result = await sp.GetRequiredService<ITransactionProvider>().ExecuteInTransactionAsync(new TransactionOptions(), async (boundary, ct) =>
        {
            AddOrder(sp);
            pending.Orders.Add(new BusinessOrder { Id = Guid.NewGuid(), Name = "pending" });

            (await inbox.RegisterProcessedAsync(message, context, ct)).ExpectRight();
            (await inbox.RegisterProcessedAsync(handler, message, context, ct)).ExpectRight();
            (await inbox.IsAlreadyProcessedAsync(message, context, ct)).ExpectRight().Should().BeFalse();
            (await inbox.IsAlreadyProcessedAsync(handler, message, context, ct)).ExpectRight().Should().BeFalse();

            boundary.IsRollbackOnly.Should().BeFalse();
            pending.Database.CurrentTransaction.Should().BeNull();
            return Either<Exception, Unit>.Right(Unit.Default);
        });

        result.ExpectRight();
        Count(_orders, "Orders").Should().Be(1);
        Count(_other, "Orders").Should().Be(0);
        InboxRows(_other).Should().Be(0);
        pending.ChangeTracker.Entries().Should().ContainSingle().Which.State.Should().Be(EntityState.Added);
    }

    [Fact]
    public async Task Row1_WithoutATransactionTheInboxOfAnotherStoreDeduplicates()
    {
        await using var provider = Build(OtherStore);
        await using var scope = provider.CreateAsyncScope();
        var inbox = scope.ServiceProvider.GetRequiredService<IMessageInbox>();
        var (message, context) = (new PlaceOrder(), Context(scope.ServiceProvider));

        (await inbox.IsAlreadyProcessedAsync(message, context)).ExpectRight().Should().BeFalse();
        (await inbox.RegisterProcessedAsync(message, context)).ExpectRight();
        (await inbox.IsAlreadyProcessedAsync(message, context)).ExpectRight().Should().BeTrue();

        Count(_other, "InboxProcessedMessages").Should().Be(1);
    }

    [Theory]
    [InlineData("")]
    [InlineData(OtherStore)]
    [InlineData(null)]
    public async Task Row2_OnTheSameConnectionASecondDeliveryIsRecognised_WhateverTheRegistration(string? inboxStore)
    {
        await using var provider = Build(inboxStore, sameConnection: true, handlerLevel: true);
        var command = new PlaceOrder();

        (await DispatchAsync(provider, command)).ExpectRight();
        (await DispatchAsync(provider, command)).ExpectRight();

        Count(_orders, "Orders").Should().Be(1);
        Count(_orders, "InboxProcessedMessages").Should().Be(1);
        Count(_orders, "InboxProcessedHandlers").Should().Be(1);
    }

    [Theory]
    [InlineData("")]
    [InlineData(OtherStore)]
    [InlineData(null)]
    public async Task Row2_OnTheSameConnectionTheInboxRowRollsBackWithTheHandler(string? inboxStore)
    {
        await using var provider = Build(inboxStore, sameConnection: true);
        var boom = new InvalidOperationException("boom");

        var result = await InTransactionAsync(provider, async (sp, ct) =>
        {
            var inbox = sp.GetRequiredService<IMessageInbox>();
            var message = new PlaceOrder();
            (await inbox.RegisterProcessedAsync(message, Context(sp), ct)).ExpectRight();
            (await inbox.RegisterProcessedAsync(new StubHandler(), message, Context(sp), ct)).ExpectRight();
            (await inbox.IsAlreadyProcessedAsync(message, Context(sp), ct)).ExpectRight().Should().BeTrue();
            return boom;
        });

        result.ExpectLeft().Should().BeSameAs(boom);
        Count(_orders, "Orders").Should().Be(0);
        InboxRows(_orders).Should().Be(0);
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    public async Task Row4_AnotherConnectionOfTheSameStoreOrOfNoneIsRejected(string? inboxStore)
    {
        await using var provider = Build(inboxStore, handlerLevel: true);

        (await DispatchAsync(provider, new PlaceOrder())).ExpectLeft().Should().BeOfType<TransactionGuaranteeException>();
        await RejectsAsync(provider, (sp, ct) => sp.GetRequiredService<IMessageInbox>().RegisterProcessedAsync(new PlaceOrder(), Context(sp), ct));

        Count(_orders, "Orders").Should().Be(0);
        InboxRows(_other).Should().Be(0);
    }

    [Fact]
    public async Task AnotherCoordinatorImplementationKeepsRejecting()
    {
        await using var provider = Build(OtherStore, wrapCoordinator: true);

        await RejectsAsync(provider, (sp, ct) => sp.GetRequiredService<IMessageInbox>().RegisterProcessedAsync(new PlaceOrder(), Context(sp), ct));

        Count(_orders, "Orders").Should().Be(0);
    }

    [Theory]
    [InlineData("")]
    [InlineData(OtherStore)]
    [InlineData(null)]
    public async Task TheOutboxOnAnotherConnectionIsRejected_WhateverTheRegistration(string? outboxStore)
    {
        await using var provider = Build(outboxStore);

        await RejectsAsync(provider, (sp, ct) => sp.GetRequiredService<IMessageOutbox>()
            .SaveMessageAsync(new(Guid.NewGuid(), "type", "payload", new MessageContextHeaders(), null), ct));

        Count(_orders, "Orders").Should().Be(0);
        Count(_other, "OutboxMessages").Should().Be(0);
    }

    /// <summary>The operation is refused, and the transaction rolls back although the caller ignores the refusal.</summary>
    private static async Task RejectsAsync(IServiceProvider provider, Func<IServiceProvider, CancellationToken, Task<Either<Exception, Unit>>> operation)
    {
        Either<Exception, Unit> refused = Unit.Default;

        var result = await InTransactionAsync(provider, async (sp, ct) =>
        {
            refused = await operation(sp, ct);
            return Unit.Default;
        });

        refused.ExpectLeft().Should().BeOfType<TransactionGuaranteeException>();
        result.ExpectLeft().Should().BeOfType<TransactionAbortedException>();
    }

    private static async Task<Either<Exception, Unit>> InTransactionAsync(
        IServiceProvider provider, Func<IServiceProvider, CancellationToken, Task<Either<Exception, Unit>>> work)
    {
        await using var scope = provider.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ITransactionProvider>().ExecuteInTransactionAsync(new TransactionOptions(), (_, ct) =>
        {
            AddOrder(scope.ServiceProvider);
            return work(scope.ServiceProvider, ct);
        });
    }

    private static async Task<Either<Exception, Unit>> DispatchAsync(IServiceProvider provider, PlaceOrder command)
    {
        await using var scope = provider.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ICommandDispatcher>().DispatchAsync(command, default);
    }

    private ServiceProvider Build(string? inboxStore, bool sameConnection = false, bool handlerLevel = false, bool wrapCoordinator = false,
        bool sharedConnection = false)
    {
        var services = new ServiceCollection();
        services.AddSingleton<ILogger<MessageHandlerAdapter>>(NullLogger<MessageHandlerAdapter>.Instance);
        services.AddMessages();
        services.AddCommands();
        services.Configure<MessageHandlerExtractorConfiguration>(o => o.Handlers.Add(typeof(PlaceOrderHandler)));
        services.AddTransactionalMessaging();

        services.AddScoped(_ => new SqliteConnection(_orders.ConnectionString));
        services.AddDbContext<OrdersMessagingDbContext>((sp, o) => o.UseSqlite(sp.GetRequiredService<SqliteConnection>()));
        if (sharedConnection)
        {
            services.AddEntityFrameworkSharedConnection(_ => new SqliteConnection(_other.ConnectionString), inboxStore);
            services.AddTransactionalDbContext<DetachedMessagingDbContext>((_, connection, o) => o.UseSqlite(connection), inboxStore);
        }
        else
        {
            services.AddDbContext<DetachedMessagingDbContext>((sp, o) =>
            {
                if (sameConnection)
                    o.UseSqlite(sp.GetRequiredService<SqliteConnection>());
                else
                    o.UseSqlite(_other.ConnectionString);
            });
        }

        services.AddEntityFrameworkMessageTransactions<OrdersMessagingDbContext>();
        // null: the context is registered for no store.
        if (inboxStore is not null)
            services.AddEntityFrameworkMessageTransactions(ef => ef.AddDbContext<DetachedMessagingDbContext>(inboxStore));
        services.AddInbox(o => o.EnableHandlerLevel = handlerLevel);
        services.AddEntityFrameworkInbox<DetachedMessagingDbContext>();
        services.AddEntityFrameworkOutbox<DetachedMessagingDbContext>();

        if (wrapCoordinator)
        {
            var own = services.Single(d => d.ServiceType == typeof(IEfTransactionCoordinator));
            services.Remove(own);
            services.AddScoped<IEfTransactionCoordinator>(sp => new WrappedCoordinator((IEfTransactionCoordinator)own.ImplementationFactory!(sp)));
        }

        return services.BuildServiceProvider();
    }

    private static SqliteConnection Database()
    {
        var connection = new SqliteConnection($"Data Source={Guid.NewGuid():N};Mode=Memory;Cache=Shared;Pooling=False;Default Timeout=1");
        connection.Open();
        using var db = new OrdersMessagingDbContext(new DbContextOptionsBuilder<OrdersMessagingDbContext>().UseSqlite(connection).Options);
        db.Database.EnsureCreated();
        return connection;
    }

    private static void AddOrder(IServiceProvider sp)
        => sp.GetRequiredService<OrdersMessagingDbContext>().Orders.Add(new BusinessOrder { Id = Guid.NewGuid(), Name = "order" });

    private static int InboxRows(SqliteConnection database) => Count(database, "InboxProcessedMessages") + Count(database, "InboxProcessedHandlers");

    private static int Count(SqliteConnection database, string table)
    {
        using var command = database.CreateCommand();
        command.CommandText = $"SELECT COUNT(*) FROM \"{table}\"";
        return Convert.ToInt32(command.ExecuteScalar());
    }

    private static MessageContext Context(IServiceProvider sp) => new(new Dictionary<string, string>(), sp);

    private sealed record PlaceOrder : Command;

    private sealed class PlaceOrderHandler(IServiceProvider sp) : ICommandHandler<PlaceOrder>
    {
        public Task<Either<Exception, Unit>> HandleAsync(PlaceOrder message, IMessageContext context, CancellationToken cancellationToken)
        {
            AddOrder(sp);
            return Task.FromResult(Either<Exception, Unit>.Right(Unit.Default));
        }
    }

    private sealed class StubHandler : IMessageHandler
    {
        public MessageHandlerDescription HandlerDescription { get; } = new("handler-1", typeof(object), typeof(IMessage), null);

        public Task<Either<Exception, object>> HandleAsync(IMessage message, IMessageContext context, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    private sealed class WrappedCoordinator(IEfTransactionCoordinator inner) : IEfTransactionCoordinator
    {
        public IEfTransaction? CurrentTransaction => inner.CurrentTransaction;

        public Task<Either<Exception, TResult>> ExecuteInTransactionAsync<TResult>(EfTransactionOptions options, Func<IEfTransaction, CancellationToken, Task<Either<Exception, TResult>>> action, CancellationToken cancellationToken = default) =>
            inner.ExecuteInTransactionAsync(options, action, cancellationToken);

        public Task<Either<Exception, Unit>> ExecuteInTransactionAsync(EfTransactionOptions options, Func<IEfTransaction, CancellationToken, Task<Either<Exception, Unit>>> action, CancellationToken cancellationToken = default) =>
            inner.ExecuteInTransactionAsync(options, action, cancellationToken);

        public void EnlistDbContext(DbContext dbContext, string? storeKey = null) => inner.EnlistDbContext(dbContext, storeKey);

        public void EnsureEnlisted(DbContext dbContext, string? storeKey = null) => inner.EnsureEnlisted(dbContext, storeKey);

        public bool IsTransientFailure(Exception exception, EfTransactionCompletionState completionState) => inner.IsTransientFailure(exception, completionState);
    }
}
