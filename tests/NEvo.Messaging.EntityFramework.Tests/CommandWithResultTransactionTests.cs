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
using NEvo.Messaging.Handling;
using NEvo.Messaging.Transactions;
using NEvo.Transactions;

namespace NEvo.Messaging.EntityFramework.Tests;

public sealed class CommandWithResultTransactionTests : IDisposable
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"nevo-cmd-result-{Guid.NewGuid():N}.db");
    private string ConnectionString => $"Data Source={_dbPath};Pooling=False";

    public CommandWithResultTransactionTests()
    {
        using var db = CreateReadContext();
        db.Database.EnsureCreated();
    }

    public void Dispose()
    {
        if (File.Exists(_dbPath))
        {
            File.Delete(_dbPath);
        }
    }

    private OrdersMessagingDbContext CreateReadContext() =>
        new(new DbContextOptionsBuilder<OrdersMessagingDbContext>().UseSqlite(ConnectionString).Options);

    private ServiceProvider BuildProvider(Action<TransactionalMessagingOptions>? configure = null, Action<IServiceCollection>? extra = null)
    {
        var services = new ServiceCollection();
        services.AddSingleton<ILogger<MessageHandlerAdapter>>(NullLogger<MessageHandlerAdapter>.Instance);
        services.AddMessages();
        services.AddCommands();
        services.AddDbContext<OrdersMessagingDbContext>(o => o.UseSqlite(ConnectionString).AddInterceptors(new DeferredBegin()));
        services.AddEntityFrameworkMessageTransactions<OrdersMessagingDbContext>();
        services.AddTransactionalMessaging(o =>
        {
            o.Retry.BaseDelay = TimeSpan.FromMilliseconds(1);
            o.Retry.MaxDelay = TimeSpan.FromMilliseconds(5);
            o.Retry.UseJitter = false;
            o.Retry.MaxRetryAttempts = 2;
            configure?.Invoke(o);
        });
        services.Configure<MessageHandlerExtractorConfiguration>(o =>
        {
            o.Handlers.Add(typeof(CreateOrderWithResultHandler));
            o.Handlers.Add(typeof(FailingOrderWithResultHandler));
            o.Handlers.Add(typeof(RetryingOrderWithResultHandler));
            o.Handlers.Add(typeof(RequiresNewOrderWithResultHandler));
            o.Handlers.Add(typeof(OuterDispatchAsBaseHandler));
        });
        extra?.Invoke(services);
        return services.BuildServiceProvider();
    }

    public sealed record CreateOrderWithResult(string Name) : Command<string>;
    public sealed record FailingOrderWithResult(string Name) : Command<string>;

    [Transactional(TransactionPropagation.Required, Retry = TransactionRetryMode.Enabled)]
    public sealed record RetryingOrderWithResult(string Name) : Command<string>;

    [Transactional(TransactionPropagation.RequiresNew)]
    public sealed record RequiresNewOrderWithResult(string Name) : Command<string>;

    public sealed record OuterDispatchAsBase(Command Inner) : Command;

    public sealed class RetryCounter
    {
        public int Attempts { get; set; }
    }

    public sealed class CreateOrderWithResultHandler(OrdersMessagingDbContext db) : ICommandHandler<CreateOrderWithResult, string>
    {
        public Task<Either<Exception, string>> HandleAsync(CreateOrderWithResult command, IMessageContext context, CancellationToken cancellationToken)
        {
            db.Orders.Add(new BusinessOrder { Id = Guid.NewGuid(), Name = command.Name });
            return Task.FromResult<Either<Exception, string>>($"created:{command.Name}");
        }
    }

    public sealed class FailingOrderWithResultHandler(OrdersMessagingDbContext db) : ICommandHandler<FailingOrderWithResult, string>
    {
        public Task<Either<Exception, string>> HandleAsync(FailingOrderWithResult command, IMessageContext context, CancellationToken cancellationToken)
        {
            db.Orders.Add(new BusinessOrder { Id = Guid.NewGuid(), Name = command.Name });
            return Task.FromResult<Either<Exception, string>>(new MessageRefusedException("order.rejected", "Rejected."));
        }
    }

    public sealed class RetryingOrderWithResultHandler(OrdersMessagingDbContext db, RetryCounter counter) : ICommandHandler<RetryingOrderWithResult, string>
    {
        public Task<Either<Exception, string>> HandleAsync(RetryingOrderWithResult command, IMessageContext context, CancellationToken cancellationToken)
        {
            counter.Attempts++;
            db.Orders.Add(new BusinessOrder { Id = Guid.NewGuid(), Name = $"{command.Name}-try-{counter.Attempts}" });
            if (counter.Attempts == 1)
            {
                return Task.FromResult<Either<Exception, string>>(new TimeoutException("transient failure"));
            }

            return Task.FromResult<Either<Exception, string>>($"ok-attempt-{counter.Attempts}");
        }
    }

    public sealed class RequiresNewOrderWithResultHandler(OrdersMessagingDbContext db) : ICommandHandler<RequiresNewOrderWithResult, string>
    {
        public Task<Either<Exception, string>> HandleAsync(RequiresNewOrderWithResult command, IMessageContext context, CancellationToken cancellationToken)
        {
            db.Orders.Add(new BusinessOrder { Id = Guid.NewGuid(), Name = command.Name });
            return Task.FromResult<Either<Exception, string>>($"isolated:{command.Name}");
        }
    }

    public sealed class OuterDispatchAsBaseHandler(ICommandDispatcher commands) : ICommandHandler<OuterDispatchAsBase>
    {
        public Task<Either<Exception, Unit>> HandleAsync(OuterDispatchAsBase command, IMessageContext context, CancellationToken cancellationToken)
            => commands.DispatchAsync(command.Inner, cancellationToken);
    }

    [Fact]
    public async Task DispatchAsync_TypedCommandOnRight_CommitsAndReturnsValue()
    {
        // Arrange
        await using var provider = BuildProvider();
        await using var scope = provider.CreateAsyncScope();
        var commands = scope.ServiceProvider.GetRequiredService<ICommandDispatcher>();

        // Act
        var result = await commands.DispatchAsync(new CreateOrderWithResult("alpha"), CancellationToken.None);

        // Assert
        result.Should().BeRight().Which.Should().Be("created:alpha");
        using var verify = CreateReadContext();
        verify.Orders.Select(o => o.Name).Should().Equal("alpha");
    }

    [Fact]
    public async Task DispatchAsync_TypedCommandOnLeft_RollsBackAndReturnsLeft()
    {
        // Arrange
        await using var provider = BuildProvider();
        await using var scope = provider.CreateAsyncScope();
        var commands = scope.ServiceProvider.GetRequiredService<ICommandDispatcher>();

        // Act
        var result = await commands.DispatchAsync(new FailingOrderWithResult("rolled-back"), CancellationToken.None);

        // Assert
        result.Should().BeLeft().Which.Should().BeOfType<MessageRefusedException>()
            .Which.Code.Should().Be("order.rejected");
        using var verify = CreateReadContext();
        verify.Orders.Should().BeEmpty();
    }

    [Fact]
    public async Task DispatchAsync_TypedCommandAfterTransientFailureWithRetry_RetriesAndReturnsSuccessfulValue()
    {
        // Arrange
        var counter = new RetryCounter();
        await using var provider = BuildProvider(extra: services => services.AddSingleton(counter));
        await using var scope = provider.CreateAsyncScope();
        var commands = scope.ServiceProvider.GetRequiredService<ICommandDispatcher>();

        // Act
        var result = await commands.DispatchAsync(new RetryingOrderWithResult("beta"), CancellationToken.None);

        // Assert
        result.Should().BeRight().Which.Should().Be("ok-attempt-2");
        counter.Attempts.Should().Be(2);
        using var verify = CreateReadContext();
        verify.Orders.Select(o => o.Name).Should().Equal("beta-try-2");
    }

    [Fact]
    public async Task DispatchAsync_TypedCommandAsBaseCommandWithRetryEnabled_CommitsOnceAndReturnsUnit()
    {
        // Arrange
        await using var provider = BuildProvider(o => o.DefaultRetryMode = TransactionRetryMode.Enabled);
        await using var scope = provider.CreateAsyncScope();
        var commands = scope.ServiceProvider.GetRequiredService<ICommandDispatcher>();
        Command command = new CreateOrderWithResult("base-retry");

        // Act
        var result = await commands.DispatchAsync(command, CancellationToken.None);

        // Assert
        result.Should().BeRight().Which.Should().Be(Unit.Default);
        using var verify = CreateReadContext();
        verify.Orders.Select(o => o.Name).Should().Equal("base-retry");
    }

    [Fact]
    public async Task DispatchAsync_TypedCommandAsBaseCommandNestedWithRequiresNew_CommitsOnceAndReturnsUnit()
    {
        // Arrange
        await using var provider = BuildProvider();
        await using var scope = provider.CreateAsyncScope();
        var commands = scope.ServiceProvider.GetRequiredService<ICommandDispatcher>();
        var outer = new OuterDispatchAsBase(new RequiresNewOrderWithResult("nested-requires-new"));

        // Act
        var result = await commands.DispatchAsync(outer, CancellationToken.None);

        // Assert
        result.Should().BeRight().Which.Should().Be(Unit.Default);
        using var verify = CreateReadContext();
        verify.Orders.Select(o => o.Name).Should().Equal("nested-requires-new");
    }

    /// <summary>Deferred BEGIN, so a nested RequiresNew transaction can write on SQLite while the outer one has not written yet.</summary>
    private sealed class DeferredBegin : DbTransactionInterceptor
    {
        public override ValueTask<InterceptionResult<DbTransaction>> TransactionStartingAsync(DbConnection connection,
            TransactionStartingEventData data, InterceptionResult<DbTransaction> result, CancellationToken token = default)
            => new(InterceptionResult<DbTransaction>.SuppressWithResult(
                ((SqliteConnection)connection).BeginTransaction(IsolationLevel.Serializable, deferred: true)));
    }
}
