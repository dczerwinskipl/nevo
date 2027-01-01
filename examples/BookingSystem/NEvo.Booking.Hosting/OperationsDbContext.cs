using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using NEvo.Messaging.EntityFramework;

namespace NEvo.Booking.Hosting;

/// <summary>
/// The repeatable operations of a host. It belongs to the host and not to a module: the pipeline runs before a module handles
/// the command, and the modules of the monolith share one database and transaction.
/// </summary>
public sealed class OperationsDbContext(DbContextOptions<OperationsDbContext> options) : DbContext(options), IOperationDbContext
{
    public const string Schema = "operations";

    public DbSet<OperationRow> Operations => Set<OperationRow>();

    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.ApplyOperationConfiguration(schema: Schema);
}

/// <summary>For <c>dotnet ef migrations add</c>; the connection is never opened.</summary>
internal sealed class OperationsDesignTimeFactory : IDesignTimeDbContextFactory<OperationsDbContext>
{
    public OperationsDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<OperationsDbContext>()
            .UseSqlServer("Server=design-time;Database=design-time", sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", OperationsDbContext.Schema))
            .Options);
}
