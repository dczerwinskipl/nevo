using Microsoft.Data.Sqlite;

namespace NEvo.Messaging.EntityFramework.Tests;

/// <summary>
/// An in-memory SQLite database which lives as long as the shared connection stays open.
/// </summary>
public sealed class SqliteInMemoryDatabase : IDisposable
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");

    public SqliteInMemoryDatabase() => _connection.Open();

    public SqliteConnection Connection => _connection;

    public DbContextOptions<TContext> CreateOptions<TContext>() where TContext : DbContext =>
        new DbContextOptionsBuilder<TContext>().UseSqlite(_connection).Options;

    public void Dispose() => _connection.Dispose();
}
