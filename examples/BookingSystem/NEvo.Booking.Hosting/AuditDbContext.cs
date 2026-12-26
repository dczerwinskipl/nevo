using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using NEvo.Audit.EntityFramework;

namespace NEvo.Booking.Hosting;

/// <summary>
/// The audit log of a host. It belongs to the host and not to a module: NEvo allows one log per database, and the modules of the
/// monolith share one.
/// </summary>
public sealed class AuditDbContext(DbContextOptions<AuditDbContext> options) : DbContext(options)
{
    public const string Schema = "audit";

    protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.ApplyNevoAudit(schema: Schema);
}

/// <summary>For <c>dotnet ef migrations add</c>; the connection is never opened.</summary>
internal sealed class AuditDesignTimeFactory : IDesignTimeDbContextFactory<AuditDbContext>
{
    public AuditDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<AuditDbContext>()
            .UseSqlServer("Server=design-time;Database=design-time", sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", AuditDbContext.Schema))
            .Options);
}
