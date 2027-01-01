using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace NEvo.Booking.Reservations.Persistence;

/// <summary>For <c>dotnet ef migrations add</c>; the connection is never opened.</summary>
internal sealed class ReservationsDesignTimeFactory : IDesignTimeDbContextFactory<ReservationsDbContext>
{
    public ReservationsDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<ReservationsDbContext>()
            .UseSqlServer("Server=design-time;Database=design-time", sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", ReservationsDbContext.Schema))
            .Options);
}
