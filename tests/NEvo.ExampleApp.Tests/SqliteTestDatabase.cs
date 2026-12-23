using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Internal;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using NEvo.EntityFramework.Migrations;

namespace NEvo.ExampleApp.Tests;

/// <summary>A SQLite file of one host, deleted with it.</summary>
internal sealed class SqliteTestDatabase(string name) : IDisposable
{
    public string FilePath { get; } = Path.Combine(Path.GetTempPath(), $"nevo-{name}-{Guid.NewGuid():N}.db");

    public string ConnectionString => $"Data Source={FilePath};Default Timeout=10;Pooling=False";

    /// <summary>Replaces the SQL Server registration (Aspire's pooled context and its migration worker) of a business context.</summary>
    public void Replace<TContext>(IServiceCollection services) where TContext : DbContext
    {
        services.RemoveAll<DbContextOptions<TContext>>();
        services.RemoveAll(typeof(IDbContextOptionsConfiguration<TContext>));
        services.RemoveAll<TContext>();
        services.RemoveAll(typeof(IDbContextPool<TContext>));
        services.RemoveAll(typeof(IScopedDbContextLease<TContext>));
        // Only this worker: the IAM hosted services (catalog, bootstrap) must run.
        foreach (var worker in services.Where(d => d.ServiceType == typeof(IHostedService)
                                                   && d.ImplementationType == typeof(MigrationBackgroundService<TContext>)).ToList())
            services.Remove(worker);
        services.AddDbContext<TContext>(o => o.UseSqlite(ConnectionString));
    }

    public List<string> Tables()
    {
        using var connection = new SqliteConnection(ConnectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT name FROM sqlite_master WHERE type = 'table'";
        using var reader = command.ExecuteReader();
        var tables = new List<string>();
        while (reader.Read())
            tables.Add(reader.GetString(0));
        return tables;
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        foreach (var file in new[] { FilePath, FilePath + "-wal", FilePath + "-shm", FilePath + "-journal" })
        {
            try { File.Delete(file); } catch (IOException) { }
        }
    }
}
