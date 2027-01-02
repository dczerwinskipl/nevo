using Microsoft.EntityFrameworkCore;
using NEvo.Booking.Reservations.Domain;
using NEvo.EntityFramework;

namespace NEvo.Booking.Reservations.Persistence;

/// <summary>The data of the module, in a schema of its own. The host chooses the connection and the provider.</summary>
public sealed class ReservationsDbContext(DbContextOptions<ReservationsDbContext> options) : DbContext(options)
{
    public const string Schema = "reservations";

    public DbSet<Reservation> Reservations => Set<Reservation>();

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        configurationBuilder.ConvertTypedIds(typeof(Reservation).Assembly);
        // The database filters by the times (overdue), and not every provider can compare a DateTimeOffset: SQLite cannot.
        configurationBuilder.Properties<DateTimeOffset>().HaveConversion<UtcDateTimeConverter>();
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.Entity<Reservation>(reservation =>
        {
            reservation.ToTable("Reservations");
            reservation.HasKey(x => x.Id);
            reservation.Property(x => x.Id).ValueGeneratedNever();
            reservation.Property(x => x.HotelId);
            reservation.Property(x => x.RoomId);
            reservation.Property(x => x.HoldId);
            reservation.Property(x => x.ConfirmBy);
            reservation.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
            // Shadow concurrency version: new on every stored change, checked on every write.
            reservation.HasVersion();
            reservation.HasIndex(x => x.HotelId);
            reservation.ComplexProperty(x => x.Period, period =>
            {
                period.Property(x => x.Start).HasColumnName("Start");
                period.Property(x => x.End).HasColumnName("End");
            });
            // In the same row, and absent without a proposal.
            reservation.ComplexProperty(x => x.Proposal, proposal =>
            {
                proposal.Property(x => x.HoldId).HasColumnName("ProposedHoldId");
                proposal.Property(x => x.ConfirmBy).HasColumnName("ProposedConfirmBy");
                proposal.ComplexProperty(x => x.Period, period =>
                {
                    period.Property(x => x.Start).HasColumnName("ProposedStart");
                    period.Property(x => x.End).HasColumnName("ProposedEnd");
                });
            });
        });
    }
}
