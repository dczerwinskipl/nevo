using NEvo.Booking.Operations;
using Microsoft.EntityFrameworkCore;
using NEvo.Booking.Reservations.Domain;

namespace NEvo.Booking.Reservations;

/// <summary>The data of the module, in a schema of its own. The host chooses the connection and the provider.</summary>
public sealed class ReservationsDbContext(DbContextOptions<ReservationsDbContext> options) : DbContext(options)
{
    public const string Schema = "reservations";

    public DbSet<Reservation> Reservations => Set<Reservation>();

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder) =>
        configurationBuilder.ConvertTypedIds(typeof(Reservation).Assembly);

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema).ApplyUserOperations();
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
            // Of two changes of the same old state one fails, so no operation works with a state that is gone.
            reservation.Property(x => x.Version).IsConcurrencyToken();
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
