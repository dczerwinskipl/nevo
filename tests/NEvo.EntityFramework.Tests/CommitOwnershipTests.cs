using LanguageExt;
using Microsoft.Extensions.DependencyInjection;
using NEvo.EntityFramework.Transactions;
using NEvo.Transactions;

namespace NEvo.EntityFramework.Tests;

/// <summary>A14 (audit.md §8.3): only the coordinator begins, commits and rolls back the transaction it owns.</summary>
public sealed class CommitOwnershipTests : IDisposable
{
    private readonly SharedSqlite _db = new();

    public void Dispose() => _db.Dispose();

    private ServiceProvider Provider(bool pooled = false)
    {
        var services = new ServiceCollection();
        void Configure(DbContextOptionsBuilder o) => o.UseSqlite(_db.ConnectionString);
        if (pooled) services.AddDbContextPool<OrdersDb>(Configure); else services.AddDbContext<OrdersDb>(Configure);
        services.AddEntityFrameworkTransactions<OrdersDb>();
        return services.BuildServiceProvider();
    }

    private static Task<Either<Exception, Unit>> Ok() => Task.FromResult<Either<Exception, Unit>>(Unit.Default);

    [Fact]
    public async Task CoordinatorOwned_WithoutTheEngine_RejectsCommitRollbackAndBeginFromOutside_AndStaysUsable()
    {
        await using var provider = Provider();
        await using var scope = provider.CreateAsyncScope();
        var coordinator = scope.ServiceProvider.GetRequiredService<IEfTransactionCoordinator>();
        var orders = scope.ServiceProvider.GetRequiredService<OrdersDb>();
        IEfTransaction? seen = null;

        var result = await coordinator.ExecuteInTransactionAsync(new EfTransactionOptions(), async (tx, ct) =>
        {
            seen = tx;
            orders.Orders.Add(new Order { Id = 1, Name = "a" });
            await orders.SaveChangesAsync(ct);

            var commit = () => orders.Database.CommitTransactionAsync(ct);
            await commit.Should().ThrowAsync<EfTransactionGuaranteeException>();
            var rollback = () => orders.Database.RollbackTransactionAsync(ct);
            await rollback.Should().ThrowAsync<EfTransactionGuaranteeException>();
            var begin = () => orders.Database.BeginTransactionAsync(ct);
            await begin.Should().ThrowAsync<InvalidOperationException>("EF itself refuses a nested begin; the interceptor covers a begin EF would allow");
            ((Action)(() => orders.Database.CommitTransaction())).Should().Throw<EfTransactionGuaranteeException>();
            ((Action)(() => orders.Database.RollbackTransaction())).Should().Throw<EfTransactionGuaranteeException>();
            ((Action)(() => orders.Database.BeginTransaction())).Should().Throw<InvalidOperationException>();

            // Still usable: the transaction is active and the coordinator can roll it back.
            tx.State.Should().Be(EfTransactionCompletionState.Active);
            orders.Orders.Add(new Order { Id = 2, Name = "b" });
            await orders.SaveChangesAsync(ct);
            return Unit.Default;
        });

        result.IsRight.Should().BeTrue();
        seen!.State.Should().Be(EfTransactionCompletionState.Committed);
        _db.CountOrders().Should().Be(2);
    }

    [Fact]
    public async Task CoordinatorOwned_CommitFromOutsideThenLeft_RollsBackEverything()
    {
        await using var provider = Provider();
        await using var scope = provider.CreateAsyncScope();
        var coordinator = scope.ServiceProvider.GetRequiredService<IEfTransactionCoordinator>();
        var orders = scope.ServiceProvider.GetRequiredService<OrdersDb>();

        var result = await coordinator.ExecuteInTransactionAsync(new EfTransactionOptions(), async (tx, ct) =>
        {
            orders.Orders.Add(new Order { Id = 1, Name = "a" });
            await orders.SaveChangesAsync(ct);
            try
            {
                await orders.Database.CommitTransactionAsync(ct);
            }
            catch (EfTransactionGuaranteeException ex)
            {
                return ex;
            }

            return Unit.Default;
        });

        result.IsLeft.Should().BeTrue();
        _db.CountOrders().Should().Be(0, "the rejected commit never reached the database and the coordinator rolled back");
    }

    [Fact]
    public async Task EngineOwned_RejectsCommitAndRollbackByTheCaller_AndTheEngineRollsBack()
    {
        await using var provider = Provider();
        await using var scope = provider.CreateAsyncScope();
        var executor = scope.ServiceProvider.GetRequiredService<ITransactionalExecutor>();
        Exception? rejected = null;

        var result = await executor.ExecuteAsync<IServiceProvider, Unit>(TransactionPolicy.Required, async (services, ct) =>
        {
            var orders = services.GetRequiredService<OrdersDb>();
            orders.Orders.Add(new Order { Id = 1, Name = "a" });
            await orders.SaveChangesAsync(ct);
            try { await orders.Database.CommitTransactionAsync(ct); }
            catch (Exception ex) { rejected = ex; }
            try { await orders.Database.RollbackTransactionAsync(ct); }
            catch (Exception ex) { rejected ??= ex; }
            return rejected is null ? Unit.Default : rejected;
        });

        rejected.Should().BeOfType<EfTransactionGuaranteeException>();
        result.IsLeft.Should().BeTrue();
        _db.CountOrders().Should().Be(0);
    }

    [Fact]
    public async Task EngineOwned_NormalCommitAndRollback_AreNotAffected()
    {
        await using var provider = Provider();
        await using var scope = provider.CreateAsyncScope();
        var executor = scope.ServiceProvider.GetRequiredService<ITransactionalExecutor>();

        (await executor.ExecuteAsync<IServiceProvider, Unit>(TransactionPolicy.Required, async (services, ct) =>
        {
            var orders = services.GetRequiredService<OrdersDb>();
            orders.Orders.Add(new Order { Id = 1, Name = "a" });
            await orders.SaveChangesAsync(ct);
            return Unit.Default;
        })).IsRight.Should().BeTrue();

        (await executor.ExecuteAsync<IServiceProvider, Unit>(TransactionPolicy.Required, async (services, ct) =>
        {
            var orders = services.GetRequiredService<OrdersDb>();
            orders.Orders.Add(new Order { Id = 2, Name = "b" });
            await orders.SaveChangesAsync(ct);
            return new InvalidOperationException("fail");
        })).IsLeft.Should().BeTrue();

        _db.CountOrders().Should().Be(1);
    }

    [Fact]
    public async Task WithoutAnOwnedTransaction_ABeginCommitRollbackOnTheContextIsNotRestricted()
    {
        await using var provider = Provider();
        await using var scope = provider.CreateAsyncScope();
        var orders = scope.ServiceProvider.GetRequiredService<OrdersDb>();

        await using var tx = await orders.Database.BeginTransactionAsync();
        orders.Orders.Add(new Order { Id = 1, Name = "a" });
        await orders.SaveChangesAsync();
        await tx.CommitAsync();
        _db.CountOrders().Should().Be(1);
    }
}
