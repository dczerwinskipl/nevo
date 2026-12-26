using LanguageExt;
using Microsoft.EntityFrameworkCore;
using NEvo.Authorization;
using NEvo.Booking.Reservations.Domain;
using NEvo.Core;
using NEvo.Messaging.Events;
using static LanguageExt.Prelude;

namespace NEvo.Booking.Reservations;

internal static class ReservationPersistence
{
    public static Task<Either<Exception, Reservation>> LoadForChangeAsync(
        this IAuthorizer authorizer, ReservationsDbContext db, Guid reservationId, CancellationToken cancellationToken) =>
        authorizer.For<ManageReservations>().Query(db.Reservations)
            .Where(reservation => reservation.Id == reservationId)
            .SingleOrNoneAsync(cancellationToken)
            .RequireSome(() => new ReservationNotFoundException(reservationId));

    /// <summary>A change of a reservation that was changed meanwhile stores nothing and is a refusal: the user looks again and repeats.</summary>
    public static async Task<Either<Exception, Unit>> SaveReservationAsync(this ReservationsDbContext db, CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return unit;
        }
        catch (DbUpdateConcurrencyException)
        {
            return Refusals.ReservationChangedMeanwhile.ToException();
        }
    }

    /// <summary>
    /// Publishes what happened to a reservation. A handler in the same host runs inside the operation; when it loses a race, the
    /// operation is refused as for a lost race of its own. Every other error stays as it is.
    /// </summary>
    public static async Task<Either<Exception, Unit>> PublishChangeAsync(
        this IEventPublisher events, Event change, CancellationToken cancellationToken) =>
        (await events.PublishAsync(change, cancellationToken)).MapLeft(error =>
            error is AggregateException failures && failures.InnerExceptions.All(failure => failure is DbUpdateConcurrencyException)
                ? Refusals.ReservationChangedMeanwhile.ToException()
                : error);
}
