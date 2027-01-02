using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace NEvo.Booking.Availability.Persistence;

/// <summary>For <c>dotnet ef migrations add</c>; the connection is never opened.</summary>
internal sealed class AvailabilityDesignTimeFactory : IDesignTimeDbContextFactory<AvailabilityDbContext>
{
    public AvailabilityDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<AvailabilityDbContext>()
            .UseSqlServer("Server=design-time;Database=design-time", sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", AvailabilityDbContext.Schema))
            .Options);
}
