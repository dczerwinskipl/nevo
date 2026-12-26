using LanguageExt;
using Microsoft.EntityFrameworkCore;
using NEvo.Booking.Reservations.Contracts;
using NEvo.Messaging.Context;
using NEvo.Messaging.Events;
using static LanguageExt.Prelude;

namespace NEvo.Booking.Availability;

// What reservations no longer need. A version conflict stays an error here, so that the event is sent again (between services).
// In one host the change of the reservation is rolled back; Reservations turns the error into its own refusal. Nothing there is
// success, so an event can be repeated.

public sealed class ReservationCancelledHandler(AvailabilityDbContext db) : IEventHandler<ReservationCancelled>
{
    public async Task<Either<Exception, Unit>> HandleAsync(ReservationCancelled message, IMessageContext context, CancellationToken cancellationToken)
    {
        // Claims of one reservation are on one room today; the query does not rely on it.
        var rooms = await db.RoomsWithClaims
            .Where(room => room.Claims.Any(claim => claim.ReservationId == message.ReservationId))
            .ToListAsync(cancellationToken);

        rooms.ForEach(room => room.CancelReservation(message.ReservationId));
        await db.SaveChangesAsync(cancellationToken);
        return unit;
    }
}

public sealed class PeriodGivenUpHandler(AvailabilityDbContext db) : IEventHandler<PeriodGivenUp>
{
    public async Task<Either<Exception, Unit>> HandleAsync(PeriodGivenUp message, IMessageContext context, CancellationToken cancellationToken)
    {
        if (await db.FindRoomOfHoldAsync(message.HoldId, cancellationToken) is { } room)
        {
            room.GiveUp(message.ReservationId, message.HoldId);
            await db.SaveChangesAsync(cancellationToken);
        }

        return unit;
    }
}
