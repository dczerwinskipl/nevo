using LanguageExt;
using Microsoft.EntityFrameworkCore;
using NEvo.Booking.Reservations.Domain;
using NEvo.Booking.Reservations.Persistence;
using NEvo.Core;
using NEvo.Messaging.Ddd;
using static LanguageExt.Prelude;

namespace NEvo.Booking.Reservations.UseCases;

/// <summary>Saves a new reservation, whose id the caller chose and somebody may have used at the same moment.</summary>
internal static class NewReservations
{
    /// <summary>
    /// Adds the reservation and saves it with every other change of <paramref name="db"/>. A save that fails because the id is
    /// there is <see cref="Refusals.ReservationAlreadyMade"/>; any other failure is thrown, so that the host can try again.
    /// </summary>
    public static async Task<Either<Exception, Unit>> SaveNewAsync(
        this ReservationsDbContext db, Reservation reservation, CancellationToken cancellationToken)
    {
        var added = db.Reservations.Add(reservation);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return unit;
        }
        catch (DbUpdateException)
        {
            // Detached, or the next save would try to add it again.
            added.State = EntityState.Detached;
            if (await db.Reservations.AsNoTracking().AnyAsync(x => x.Id == reservation.Id, cancellationToken))
            {
                return Refusals.ReservationAlreadyMade.ToException();
            }

            throw;
        }
    }
}
