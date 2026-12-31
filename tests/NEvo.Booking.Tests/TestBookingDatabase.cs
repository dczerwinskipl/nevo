using System.Data.Common;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NEvo.Booking.Hosting;

namespace NEvo.Booking.Tests;

/// <summary>The database of a host under test: a SQLite file, or the SQL Server database that its configuration names.</summary>
internal static class TestBookingDatabase
{
    public static void Use(IServiceCollection services, SqliteTestDatabase? sqlite, params IInterceptor[] interceptors) =>
        Use(services, sqlite, sharedSqlite: false, interceptors);

    public static void Use(IServiceCollection services, SqliteTestDatabase? sqlite, bool sharedSqlite, params IInterceptor[] interceptors) =>
        services.Replace(ServiceDescriptor.Singleton<BookingDatabase>(sp => sqlite is null
            ? new SqlServer(sp.GetRequiredService<IConfiguration>(), interceptors)
            : new Sqlite(sp.GetRequiredService<IConfiguration>(), sqlite.ConnectionString, sharedSqlite, interceptors)));

    // A test process starts many hosts, each with its own EF service provider.
    private static void Prepare(DbContextOptionsBuilder options, IInterceptor[] interceptors)
    {
        options.ConfigureWarnings(w => w.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning));
        options.AddInterceptors(interceptors);
    }

    private sealed class SqlServer(IConfiguration configuration, IInterceptor[] interceptors) : BookingDatabase(configuration)
    {
        public override void Configure(DbContextOptionsBuilder options, DbConnection connection, string schema)
        {
            base.Configure(options, connection, schema);
            Prepare(options, interceptors);
        }
    }

    /// <summary>The migrations are written for SQL Server; on SQLite the tables are made from the models.</summary>
    private sealed class Sqlite(IConfiguration configuration, string connectionString, bool sharedSqlite, IInterceptor[] interceptors)
        : BookingDatabase(configuration)
    {
        public override DbConnection CreateConnection() => new SqliteConnection(connectionString);

        public override void Configure(DbContextOptionsBuilder options, DbConnection connection, string schema)
        {
            options.UseSqlite(connection);
            if (sharedSqlite)
                options.ReplaceService<IModelCustomizer, SharedSqliteModelCustomizer>();
            Prepare(options, interceptors);
        }

        // EnsureCreated would make the tables of the first context only. A host that starts again finds its tables there.
        public override async Task MigrateAsync(DbContext context, CancellationToken cancellationToken)
        {
            var creator = context.GetService<IRelationalDatabaseCreator>();
            var table = context.Model.GetEntityTypes().Select(t => t.GetTableName()).First(name => name is not null);
            var exists = await context.Database
                .SqlQuery<int>($"SELECT COUNT(*) AS Value FROM sqlite_master WHERE type = 'table' AND name = {table}")
                .SingleAsync(cancellationToken);
            if (exists == 0)
                await creator.CreateTablesAsync(cancellationToken);
        }
    }

    // SQLite ignores schemas, so contexts sharing one file prefix UserOperations with their schema to stay isolated.
    private sealed class SharedSqliteModelCustomizer(ModelCustomizerDependencies dependencies)
        : RelationalModelCustomizer(dependencies)
    {
        public override void Customize(ModelBuilder modelBuilder, DbContext context)
        {
            base.Customize(modelBuilder, context);
            foreach (var entity in modelBuilder.Model.GetEntityTypes())
            {
                if (entity.GetTableName() == "UserOperations" && entity.GetSchema() is { } schema)
                    entity.SetTableName($"{schema}_UserOperations");
            }
        }
    }
}
