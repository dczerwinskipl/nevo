using LanguageExt;
using Microsoft.EntityFrameworkCore;
using NEvo.Authorization;
using NEvo.Booking.Reservations.Domain;
using NEvo.Core;
using static LanguageExt.Prelude;

namespace NEvo.Booking.Reservations;

internal static class ReservationPersistence
{
    public static Task<Either<Exception, Reservation>> LoadForChangeAsync(
        this IAuthorizer authorizer, ReservationsDbContext db, ReservationId reservationId, CancellationToken cancellationToken) =>
        authorizer.For<ManageReservations>().Query(db.Reservations)
            .Where(reservation => reservation.Id == reservationId)
            .SingleOrNoneAsync(cancellationToken)
            .RequireSome(() => new ReservationNotFoundException(reservationId.Value));

    /// <summary>
    /// A change of a reservation that was changed meanwhile stores nothing. NEvo answers the conflict with 409 and its general code:
    /// the user looks again and repeats.
    /// </summary>
    public static async Task<Either<Exception, Unit>> SaveReservationAsync(this ReservationsDbContext db, CancellationToken cancellationToken)
    {
        await db.SaveChangesAsync(cancellationToken);
        return unit;
    }
}
