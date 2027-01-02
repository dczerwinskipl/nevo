using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace NEvo.Booking.RoomManagement.Persistence;

/// <summary>For <c>dotnet ef migrations add</c>; the connection is never opened.</summary>
internal sealed class RoomManagementDesignTimeFactory : IDesignTimeDbContextFactory<RoomManagementDbContext>
{
    public RoomManagementDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<RoomManagementDbContext>()
            .UseSqlServer("Server=design-time;Database=design-time", sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", RoomManagementDbContext.Schema))
            .Options);
}
