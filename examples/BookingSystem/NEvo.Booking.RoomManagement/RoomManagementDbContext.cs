using Microsoft.EntityFrameworkCore;
using NEvo.Booking.RoomManagement.Domain;

namespace NEvo.Booking.RoomManagement;

/// <summary>The data of the module, in a schema of its own. The host chooses the connection and the provider.</summary>
public sealed class RoomManagementDbContext(DbContextOptions<RoomManagementDbContext> options) : DbContext(options)
{
    public const string Schema = "rooms";

    public DbSet<Room> Rooms => Set<Room>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.Entity<Room>(room =>
        {
            room.ToTable("Rooms");
            room.HasKey(x => x.Id);
            room.Property(x => x.Id).ValueGeneratedNever();
            room.Property(x => x.HotelId);
            room.Property(x => x.Name).HasMaxLength(Room.MaxNameLength).IsRequired();
            room.Property(x => x.Capacity);
            room.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
            // Of two changes of the same old state one fails, so an inactive room is never edited.
            room.Property(x => x.Version).IsConcurrencyToken();
            room.HasIndex(x => x.HotelId);
        });
    }
}
