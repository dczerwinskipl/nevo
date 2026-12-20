using System.Data.Common;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;

namespace NEvo.EntityFramework.Tests;

public class Order { public int Id { get; set; } public string Name { get; set; } = ""; }
public class Stock { public int Id { get; set; } public int Quantity { get; set; } }

public class OrdersDb(DbContextOptions<OrdersDb> options) : DbContext(options)
{
    public DbSet<Order> Orders => Set<Order>();
}

public class InventoryDb(DbContextOptions<InventoryDb> options) : DbContext(options)
{
    public DbSet<Stock> Stocks => Set<Stock>();
}

/// <summary>A named shared-cache in-memory SQLite database kept alive by a keeper connection.</summary>
public sealed class SharedSqlite : IDisposable
{
    private readonly SqliteConnection _keeper;

    public SharedSqlite()
    {
        ConnectionString = $"Data Source=file:{Guid.NewGuid():N}?mode=memory&cache=shared";
        _keeper = new SqliteConnection(ConnectionString);
        _keeper.Open();
        using var cmd = _keeper.CreateCommand();
        cmd.CommandText = "CREATE TABLE Orders (Id INTEGER PRIMARY KEY, Name TEXT NOT NULL); CREATE TABLE Stocks (Id INTEGER PRIMARY KEY, Quantity INTEGER NOT NULL);";
        cmd.ExecuteNonQuery();
    }

    public string ConnectionString { get; }

    public DbConnection NewConnection() => new SqliteConnection(ConnectionString);

    public int CountOrders() => Scalar("SELECT COUNT(*) FROM Orders");
    public int CountStocks() => Scalar("SELECT COUNT(*) FROM Stocks");

    private int Scalar(string sql)
    {
        using var cmd = _keeper.CreateCommand();
        cmd.CommandText = sql;
        return Convert.ToInt32(cmd.ExecuteScalar());
    }

    public void Dispose() => _keeper.Dispose();
}

public sealed class CountingSaveInterceptor : SaveChangesInterceptor
{
    public int Saves;

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref Saves);
        return base.SavingChangesAsync(eventData, result, cancellationToken);
    }
}

public sealed class FailingCommitInterceptor(Exception exception) : DbTransactionInterceptor
{
    public override ValueTask<InterceptionResult> TransactionCommittingAsync(
        DbTransaction transaction, TransactionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default)
        => throw exception;
}

public sealed class CountingRetryingStrategy(ExecutionStrategyDependencies dependencies) : ExecutionStrategy(dependencies, 3, TimeSpan.Zero)
{
    protected override bool ShouldRetryOn(Exception exception) => true;
}
