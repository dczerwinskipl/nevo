using Microsoft.EntityFrameworkCore;
using NEvo.Booking.Availability.Domain;

namespace NEvo.Booking.Availability.Persistence;

/// <summary>The data of the module, in a schema of its own. The host chooses the connection and the provider.</summary>
public sealed class AvailabilityDbContext(DbContextOptions<AvailabilityDbContext> options) : DbContext(options)
{
    public const string Schema = "availability";

    public DbSet<Room> Rooms => Set<Room>();

    /// <summary>
    /// Rooms with their claims and maintenance, read one table after another and the room first. Its version is then never newer than
    /// the claims that were read, so a decision on claims that have changed meanwhile cannot be saved.
    /// </summary>
    internal IQueryable<Room> RoomsWithClaims => Rooms.AsSplitQuery();

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder) =>
        configurationBuilder.ConvertTypedIds(typeof(Room).Assembly);

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.Entity<Room>(room =>
        {
            // RoomManagement has a table Rooms, and a database without schemas (SQLite) cannot hold both.
            room.ToTable("KnownRooms");
            room.HasKey(x => x.Id);
            room.Property(x => x.Id).ValueGeneratedNever();
            room.Property(x => x.HotelId);
            room.Property(x => x.IsActive);
            // Every change of claims raises it, so of two simultaneous writers one fails.
            room.Property(x => x.Version).IsConcurrencyToken();
            room.HasIndex(x => x.HotelId);

            room.HasMany(x => x.Claims).WithOne().HasForeignKey("RoomId").IsRequired();
            room.HasMany(x => x.Maintenances).WithOne().HasForeignKey("RoomId").IsRequired();
            room.Navigation(x => x.Claims).AutoInclude();
            room.Navigation(x => x.Maintenances).AutoInclude();
        });

        modelBuilder.Entity<Claim>(claim =>
        {
            claim.ToTable("Claims");
            // A key of its own: a hold that has ended can be replaced by a new claim with the same hold id.
            claim.Property<Guid>("Id").ValueGeneratedOnAdd();
            claim.HasKey("Id");
            claim.Property(x => x.HoldId);
            claim.HasIndex(x => x.HoldId).IsUnique();
            claim.Property(x => x.ReservationId);
            claim.HasIndex(x => x.ReservationId);
            claim.Property(x => x.HoldEndsAt);
            claim.Ignore(x => x.IsFirm);
            claim.ComplexProperty(x => x.Period, period =>
            {
                period.Property(x => x.Start).HasColumnName("Start");
                period.Property(x => x.End).HasColumnName("End");
            });
        });

        modelBuilder.Entity<Maintenance>(maintenance =>
        {
            maintenance.ToTable("Maintenances");
            maintenance.HasKey(x => x.Id);
            maintenance.Property(x => x.Id).ValueGeneratedNever();
            maintenance.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
            maintenance.ComplexProperty(x => x.Period, period =>
            {
                period.Property(x => x.Start).HasColumnName("Start");
                period.Property(x => x.End).HasColumnName("End");
            });
        });
    }
}
