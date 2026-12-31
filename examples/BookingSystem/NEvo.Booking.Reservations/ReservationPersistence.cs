using NEvo.Booking.Operations;
using NEvo.Messaging.Context;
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
        this IAuthorizer authorizer, ReservationsDbContext db, ReservationId reservationId, string version, CancellationToken cancellationToken) =>
        authorizer.For<ManageReservations>().Query(db.Reservations)
            .Where(reservation => reservation.Id == reservationId)
            .SingleOrNoneAsync(cancellationToken)
            .RequireSome(() => new ReservationNotFoundException(reservationId.Value))
            .BindAsync(reservation => reservation.Version.ToString("N") == version
                ? Right<Exception, Reservation>(reservation)
                : Left<Exception, Reservation>(Conflict()));

    /// <summary>
    /// A change of a reservation that was changed meanwhile stores nothing. NEvo answers the conflict with 409 and its general code:
    /// the user looks again and repeats.
    /// </summary>
    public static async Task<Either<Exception, Unit>> SaveReservationAsync(this ReservationsDbContext db,
        Reservation reservation, CurrentOperation operation, CancellationToken cancellationToken)
    {
        // Even a no-op must test the original token in the UPDATE.
        db.Entry(reservation).Property(x => x.Version).IsModified = true;
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            operation.Made(reservation.Version);
            return unit;
        }
        catch (DbUpdateConcurrencyException)
        {
            return Conflict();
        }
    }

    private static MessageRefusedException Conflict() => new("concurrency-conflict", "The reservation changed.");
}
