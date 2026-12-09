using System.Data.Common;
using LanguageExt;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using NEvo.EntityFramework.Transactions;
using Microsoft.EntityFrameworkCore.Storage;

namespace NEvo.EntityFramework.Tests;

public sealed class EfTransactionCoordinatorTests : IDisposable
{
    private readonly SharedSqlite _db = new();
    private readonly CountingSaveInterceptor _saves = new();

    public void Dispose() => _db.Dispose();

    private ServiceProvider SingleMode(bool pooled = false, params Microsoft.EntityFrameworkCore.Diagnostics.IInterceptor[] interceptors)
    {
        var services = new ServiceCollection();
        void Configure(DbContextOptionsBuilder o) => o.UseSqlite(_db.ConnectionString).AddInterceptors([_saves, .. interceptors]);
        if (pooled) services.AddDbContextPool<OrdersDb>(Configure); else services.AddDbContext<OrdersDb>(Configure);
        services.AddEntityFrameworkTransactions<OrdersDb>();
        return services.BuildServiceProvider();
    }

    private ServiceProvider SharedMode()
    {
        var services = new ServiceCollection();
        services.AddEntityFrameworkSharedConnection(_ => _db.NewConnection());
        services.AddTransactionalDbContext<OrdersDb>((_, c, o) => o.UseSqlite(c).AddInterceptors(_saves));
        services.AddTransactionalDbContext<InventoryDb>((_, c, o) => o.UseSqlite(c));
        return services.BuildServiceProvider();
    }

    private static readonly EfTransactionOptions Default = new();

    private static Task<Either<Exception, Unit>> Ok() => UnitTask(Unit.Default);
    private static Task<Either<Exception, Unit>> UnitTask(Unit u) => Task.FromResult<Either<Exception, Unit>>(u);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SingleMode_CommitsPersistedChanges_PooledAndNonPooled(bool pooled)
    {
        await using var provider = SingleMode(pooled);
        await using var scope = provider.CreateAsyncScope();
        var coordinator = scope.ServiceProvider.GetRequiredService<IEfTransactionCoordinator>();
        var orders = scope.ServiceProvider.GetRequiredService<OrdersDb>();
        IEfTransaction? seen = null;

        var result = await coordinator.ExecuteInTransactionAsync(Default, (tx, _) =>
        {
            seen = tx;
            orders.Orders.Add(new Order { Id = 1, Name = "a" });
            return Ok();
        });

        result.IsRight.Should().BeTrue();
        _db.CountOrders().Should().Be(1);
        seen!.State.Should().Be(EfTransactionCompletionState.Committed);
        coordinator.CurrentTransaction.Should().BeNull();
        orders.Database.CurrentTransaction.Should().BeNull();
    }

    [Fact]
    public async Task SingleMode_LeftRollsBackAndClearsTracker()
    {
        await using var provider = SingleMode();
        await using var scope = provider.CreateAsyncScope();
        var coordinator = scope.ServiceProvider.GetRequiredService<IEfTransactionCoordinator>();
        var orders = scope.ServiceProvider.GetRequiredService<OrdersDb>();
        var boom = new InvalidOperationException("boom");
        IEfTransaction? seen = null;

        var result = await coordinator.ExecuteInTransactionAsync(Default, async (tx, ct) =>
        {
            seen = tx;
            orders.Orders.Add(new Order { Id = 1, Name = "a" });
            await orders.SaveChangesAsync(ct);
            return Either<Exception, Unit>.Left(boom);
        });

        result.Match(_ => null!, e => e).Should().BeSameAs(boom);
        _db.CountOrders().Should().Be(0);
        seen!.State.Should().Be(EfTransactionCompletionState.RolledBack);
        orders.ChangeTracker.Entries().Should().BeEmpty();
        orders.Database.CurrentTransaction.Should().BeNull();
    }

    [Fact]
    public async Task SharedConnection_TwoContexts_CommitAtomically_WithLazyAndPreResolvedEnlistment()
    {
        await using var provider = SharedMode();
        await using var scope = provider.CreateAsyncScope();
        var coordinator = scope.ServiceProvider.GetRequiredService<IEfTransactionCoordinator>();
        var orders = scope.ServiceProvider.GetRequiredService<OrdersDb>(); // pre-resolved

        var result = await coordinator.ExecuteInTransactionAsync(Default, (tx, _) =>
        {
            orders.Orders.Add(new Order { Id = 1, Name = "a" });
            var inventory = scope.ServiceProvider.GetRequiredService<InventoryDb>(); // lazy
            inventory.Stocks.Add(new Stock { Id = 1, Quantity = 5 });
            return Ok();
        });

        result.IsRight.Should().BeTrue();
        _db.CountOrders().Should().Be(1);
        _db.CountStocks().Should().Be(1);
    }

    [Fact]
    public async Task SharedConnection_TwoContexts_RollBackTogether()
    {
        await using var provider = SharedMode();
        await using var scope = provider.CreateAsyncScope();
        var coordinator = scope.ServiceProvider.GetRequiredService<IEfTransactionCoordinator>();
        var orders = scope.ServiceProvider.GetRequiredService<OrdersDb>();

        var result = await coordinator.ExecuteInTransactionAsync(Default, async (tx, ct) =>
        {
            orders.Orders.Add(new Order { Id = 1, Name = "a" });
            await orders.SaveChangesAsync(ct);
            var inventory = scope.ServiceProvider.GetRequiredService<InventoryDb>();
            inventory.Stocks.Add(new Stock { Id = 1, Quantity = 5 });
            await inventory.SaveChangesAsync(ct);
            return Either<Exception, Unit>.Left(new InvalidOperationException("fail"));
        });

        result.IsLeft.Should().BeTrue();
        _db.CountOrders().Should().Be(0);
        _db.CountStocks().Should().Be(0);
        orders.Database.CurrentTransaction.Should().BeNull();
    }

    [Fact]
    public async Task EnlistingContextWithDifferentConnection_FailsFast()
    {
        await using var provider = SingleMode();
        await using var scope = provider.CreateAsyncScope();
        var coordinator = scope.ServiceProvider.GetRequiredService<IEfTransactionCoordinator>();
        var orders = scope.ServiceProvider.GetRequiredService<OrdersDb>();
        await using var foreign = new InventoryDb(new DbContextOptionsBuilder<InventoryDb>().UseSqlite(_db.NewConnection()).Options);

        Exception? thrown = null;
        var result = await coordinator.ExecuteInTransactionAsync(Default, (tx, _) =>
        {
            thrown = Record.Exception(() => coordinator.EnlistDbContext(foreign));
            orders.Orders.Add(new Order { Id = 1, Name = "a" });
            return Ok();
        });

        thrown.Should().BeOfType<EfTransactionGuaranteeException>();
        result.IsRight.Should().BeTrue();
    }

    [Fact]
    public async Task EnlistingContextFromAnotherStore_FailsFast()
    {
        await using var provider = SharedMode();
        await using var scope = provider.CreateAsyncScope();
        var coordinator = scope.ServiceProvider.GetRequiredService<IEfTransactionCoordinator>();
        var inventory = scope.ServiceProvider.GetRequiredService<InventoryDb>();

        Exception? thrown = null;
        await coordinator.ExecuteInTransactionAsync(Default, (tx, _) =>
        {
            thrown = Record.Exception(() => coordinator.EnsureEnlisted(inventory, "other"));
            return Ok();
        });

        thrown.Should().BeOfType<EfTransactionGuaranteeException>();
    }

    [Fact]
    public async Task ExplicitSaveChanges_MakesCheckpointANoOp()
    {
        await using var provider = SingleMode();
        await using var scope = provider.CreateAsyncScope();
        var coordinator = scope.ServiceProvider.GetRequiredService<IEfTransactionCoordinator>();
        var orders = scope.ServiceProvider.GetRequiredService<OrdersDb>();

        var result = await coordinator.ExecuteInTransactionAsync(Default, async (tx, ct) =>
        {
            orders.Orders.Add(new Order { Id = 1, Name = "a" });
            await orders.SaveChangesAsync(ct);
            (await tx.CheckpointAsync(ct)).IsRight.Should().BeTrue();
            return Unit.Default;
        });

        result.IsRight.Should().BeTrue();
        _saves.Saves.Should().Be(1);
        _db.CountOrders().Should().Be(1);
    }

    [Fact]
    public async Task CheckpointFlushesOnlyEnlistedContextsWithChanges()
    {
        await using var provider = SharedMode();
        await using var scope = provider.CreateAsyncScope();
        var coordinator = scope.ServiceProvider.GetRequiredService<IEfTransactionCoordinator>();
        var orders = scope.ServiceProvider.GetRequiredService<OrdersDb>();

        await coordinator.ExecuteInTransactionAsync(Default, (tx, _) => Ok()); // clean contexts: nothing to flush
        _saves.Saves.Should().Be(0);

        await coordinator.ExecuteInTransactionAsync(Default, (tx, _) =>
        {
            orders.Orders.Add(new Order { Id = 1, Name = "a" });
            return Ok();
        });
        _saves.Saves.Should().Be(1);
    }

    [Fact]
    public async Task CheckpointFailure_MarksRollbackOnly_AndRollsBackEverything()
    {
        await using var provider = SingleMode();
        await using var scope = provider.CreateAsyncScope();
        var coordinator = scope.ServiceProvider.GetRequiredService<IEfTransactionCoordinator>();
        var orders = scope.ServiceProvider.GetRequiredService<OrdersDb>();
        IEfTransaction? seen = null;

        var result = await coordinator.ExecuteInTransactionAsync(Default, async (tx, ct) =>
        {
            seen = tx;
            orders.Orders.Add(new Order { Id = 1, Name = "a" });
            await orders.SaveChangesAsync(ct);
            orders.Orders.Add(new Order { Id = 2, Name = "duplicate" });
            await orders.Database.ExecuteSqlRawAsync("INSERT INTO Orders (Id, Name) VALUES (2, 'existing')", ct);
            return Unit.Default;
        });

        result.Match(_ => null!, e => e).Should().BeAssignableTo<DbUpdateException>();
        seen!.IsRollbackOnly.Should().BeTrue();
        seen.State.Should().Be(EfTransactionCompletionState.RolledBack);
        _db.CountOrders().Should().Be(0);
    }

    [Fact]
    public async Task RollbackOnlyTransaction_NeverCommits_ReturnsAbortedWithReason()
    {
        await using var provider = SingleMode();
        await using var scope = provider.CreateAsyncScope();
        var coordinator = scope.ServiceProvider.GetRequiredService<IEfTransactionCoordinator>();
        var orders = scope.ServiceProvider.GetRequiredService<OrdersDb>();
        var reason = new InvalidOperationException("nested failed");

        var result = await coordinator.ExecuteInTransactionAsync(Default, (tx, _) =>
        {
            orders.Orders.Add(new Order { Id = 1, Name = "a" });
            tx.MarkRollbackOnly(reason);
            return Ok();
        });

        var error = result.Match(_ => null!, e => e);
        error.Should().BeOfType<EfTransactionAbortedException>().Which.InnerException.Should().BeSameAs(reason);
        _db.CountOrders().Should().Be(0);
    }

    [Fact]
    public async Task Cancellation_BeforeCommit_RollsBackAndReturnsOperationCanceled()
    {
        await using var provider = SingleMode();
        await using var scope = provider.CreateAsyncScope();
        var coordinator = scope.ServiceProvider.GetRequiredService<IEfTransactionCoordinator>();
        var orders = scope.ServiceProvider.GetRequiredService<OrdersDb>();
        using var cts = new CancellationTokenSource();

        var result = await coordinator.ExecuteInTransactionAsync(Default, (tx, _) =>
        {
            orders.Orders.Add(new Order { Id = 1, Name = "a" });
            cts.Cancel();
            return Ok();
        }, cts.Token);

        result.Match(_ => null!, e => e).Should().BeAssignableTo<OperationCanceledException>();
        _db.CountOrders().Should().Be(0);
        coordinator.CurrentTransaction.Should().BeNull();
        orders.ChangeTracker.Entries().Should().BeEmpty();
    }

    [Fact]
    public async Task RollbackFailure_PreservesOriginalErrorFirst_InAggregate()
    {
        await using var provider = SharedMode();
        await using var scope = provider.CreateAsyncScope();
        var coordinator = scope.ServiceProvider.GetRequiredService<IEfTransactionCoordinator>();
        var original = new InvalidOperationException("original");

        var result = await coordinator.ExecuteInTransactionAsync(Default, (tx, _) =>
        {
            tx.DbTransaction.Rollback(); // sabotage: the coordinator's own rollback will now fail
            return Task.FromResult(Either<Exception, Unit>.Left(original));
        });

        var error = result.Match(_ => null!, e => e).Should().BeOfType<AggregateException>().Subject;
        error.InnerExceptions[0].Should().BeSameAs(original);
        error.InnerExceptions.Should().HaveCountGreaterThan(1);
        coordinator.CurrentTransaction.Should().BeNull();
        scope.ServiceProvider.GetRequiredService<IEfConnectionScope>().Should().NotBeNull();
    }

    [Fact]
    public async Task CommitFailure_IsUncertain_PreservesOriginal_AndNeverCommits()
    {
        var injected = new InvalidOperationException("link lost");
        await using var provider = SingleMode(false, new FailingCommitInterceptor(injected));
        await using var scope = provider.CreateAsyncScope();
        var coordinator = scope.ServiceProvider.GetRequiredService<IEfTransactionCoordinator>();
        var orders = scope.ServiceProvider.GetRequiredService<OrdersDb>();
        IEfTransaction? seen = null;

        var result = await coordinator.ExecuteInTransactionAsync(Default, (tx, _) =>
        {
            seen = tx;
            orders.Orders.Add(new Order { Id = 1, Name = "a" });
            return Ok();
        });

        var error = result.Match(_ => null!, e => e).Should().BeOfType<EfTransactionCommitOutcomeUncertainException>().Subject;
        error.InnerException.Should().BeSameAs(injected);
        error.TransactionId.Should().Be(seen!.TransactionId);
        seen.State.Should().Be(EfTransactionCompletionState.CommitOutcomeUncertain);
        coordinator.IsTransientFailure(error, seen.State).Should().BeFalse();
        orders.ChangeTracker.Entries().Should().BeEmpty();
        orders.Database.CurrentTransaction.Should().BeNull();
    }

    [Fact]
    public async Task MidCommitCancellation_IsUncertain()
    {
        var cancelled = new OperationCanceledException();
        await using var provider = SingleMode(false, new FailingCommitInterceptor(cancelled));
        await using var scope = provider.CreateAsyncScope();
        var coordinator = scope.ServiceProvider.GetRequiredService<IEfTransactionCoordinator>();
        var orders = scope.ServiceProvider.GetRequiredService<OrdersDb>();

        var result = await coordinator.ExecuteInTransactionAsync(Default, (tx, _) =>
        {
            orders.Orders.Add(new Order { Id = 1, Name = "a" });
            return Ok();
        });

        result.Match(_ => null!, e => e).Should().BeOfType<EfTransactionCommitOutcomeUncertainException>()
            .Which.InnerException.Should().BeSameAs(cancelled);
    }

    [Fact]
    public async Task SharedMode_CommitFailure_IsUncertain_AndConnectionDiscarded()
    {
        await using var provider = SharedMode();
        await using var scope = provider.CreateAsyncScope();
        var coordinator = scope.ServiceProvider.GetRequiredService<IEfTransactionCoordinator>();
        var connections = scope.ServiceProvider.GetRequiredService<IEfConnectionScope>();
        var before = connections.GetConnection();

        var result = await coordinator.ExecuteInTransactionAsync(Default, (tx, _) =>
        {
            tx.DbTransaction.Commit(); // sabotage: the coordinator's own commit will now fail
            return Ok();
        });

        result.Match(_ => null!, e => e).Should().BeOfType<EfTransactionCommitOutcomeUncertainException>();
        connections.GetConnection().Should().NotBeSameAs(before);
    }

    [Fact]
    public async Task RetryingExecutionStrategy_ExecutesTransactionExactlyOnce()
    {
        var services = new ServiceCollection();
        services.AddDbContext<OrdersDb>(o => o.UseSqlite(_db.ConnectionString, s => s.ExecutionStrategy(d => new CountingRetryingStrategy(d))));
        services.AddEntityFrameworkTransactions<OrdersDb>();
        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        var coordinator = scope.ServiceProvider.GetRequiredService<IEfTransactionCoordinator>();
        var orders = scope.ServiceProvider.GetRequiredService<OrdersDb>();
        orders.Database.CreateExecutionStrategy().RetriesOnFailure.Should().BeTrue();

        var calls = 0;
        var failed = await coordinator.ExecuteInTransactionAsync(Default, (tx, _) =>
        {
            calls++;
            return Task.FromResult(Either<Exception, Unit>.Left(new TimeoutException()));
        });
        failed.IsLeft.Should().BeTrue();
        calls.Should().Be(1);

        var ok = await coordinator.ExecuteInTransactionAsync(Default, async (tx, ct) =>
        {
            calls++;
            orders.Orders.Add(new Order { Id = 7, Name = "x" });
            await orders.SaveChangesAsync(ct);
            return Unit.Default;
        });
        ok.IsRight.Should().BeTrue();
        calls.Should().Be(2);
        _db.CountOrders().Should().Be(1);
    }

    [Fact]
    public async Task NestedExecute_ReturnsGuaranteeFailure()
    {
        await using var provider = SingleMode();
        await using var scope = provider.CreateAsyncScope();
        var coordinator = scope.ServiceProvider.GetRequiredService<IEfTransactionCoordinator>();

        var result = await coordinator.ExecuteInTransactionAsync(Default, async (tx, ct) =>
        {
            coordinator.HasActiveTransaction.Should().BeTrue();
            var inner = await coordinator.ExecuteInTransactionAsync(Default, (_, _) => Ok(), ct);
            inner.Match(_ => null!, e => e).Should().BeOfType<EfTransactionGuaranteeException>();
            return Unit.Default;
        });

        result.IsRight.Should().BeTrue();
    }

    [Fact]
    public async Task UnknownStore_ReturnsConfigurationFailure()
    {
        await using var provider = SingleMode();
        await using var scope = provider.CreateAsyncScope();
        var coordinator = scope.ServiceProvider.GetRequiredService<IEfTransactionCoordinator>();

        var result = await coordinator.ExecuteInTransactionAsync(new EfTransactionOptions(StoreKey: "missing"), (_, _) => Ok());

        result.Match(_ => null!, e => e).Should().BeOfType<EfTransactionConfigurationException>();
    }

    [Fact]
    public async Task IsTransientFailure_ClassifiesOnlyConfirmedRollbacksOfTransientErrors()
    {
        await using var provider = SingleMode();
        await using var scope = provider.CreateAsyncScope();
        var c = scope.ServiceProvider.GetRequiredService<IEfTransactionCoordinator>();

        c.IsTransientFailure(new TimeoutException(), EfTransactionCompletionState.RolledBack).Should().BeTrue();
        c.IsTransientFailure(new TimeoutException(), EfTransactionCompletionState.CommitOutcomeUncertain).Should().BeFalse();
        c.IsTransientFailure(new InvalidOperationException(), EfTransactionCompletionState.RolledBack).Should().BeFalse();
        c.IsTransientFailure(new OperationCanceledException(), EfTransactionCompletionState.RolledBack).Should().BeFalse();
        c.IsTransientFailure(new DbUpdateConcurrencyException(), EfTransactionCompletionState.RolledBack).Should().BeFalse();
        c.IsTransientFailure(new EfTransactionGuaranteeException("x"), EfTransactionCompletionState.RolledBack).Should().BeFalse();
    }

    [Fact]
    public void Registrations_AreAdditiveAndTryAdd()
    {
        var services = new ServiceCollection();
        services.AddEntityFrameworkTransactions<OrdersDb>();
        services.AddEntityFrameworkTransactions<InventoryDb>("inv");
        services.AddEntityFrameworkSharedConnection(_ => _db.NewConnection());
        services.AddEntityFrameworkTransactions();

        services.Count(d => d.ServiceType == typeof(IEfTransactionCoordinator)).Should().Be(1);
        services.Count(d => d.ServiceType == typeof(IEfConnectionScope)).Should().Be(1);

        var custom = new ServiceCollection();
        custom.AddScoped<IEfTransactionCoordinator>(_ => null!);
        custom.AddEntityFrameworkTransactions();
        custom.Count(d => d.ServiceType == typeof(IEfTransactionCoordinator)).Should().Be(1);
    }

    [Fact]
    public async Task MigrationService_ForwardsStoppingToken()
    {
        var services = new ServiceCollection();
        services.AddDbContext<OrdersDb>(o => o.UseSqlite("Data Source=:memory:"));
        services.AddLogging();
        await using var provider = services.BuildServiceProvider();
        var service = new Migrations.MigrationBackgroundService<OrdersDb>(
            Microsoft.Extensions.Logging.Abstractions.NullLogger<Migrations.MigrationBackgroundService<OrdersDb>>.Instance, provider);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var error = await Record.ExceptionAsync(async () =>
        {
            await service.StartAsync(cts.Token);
            await service.ExecuteTask!;
        });

        error.Should().BeAssignableTo<OperationCanceledException>();
    }
}
