using LanguageExt;
using Microsoft.EntityFrameworkCore;
using NEvo.Booking.Availability.Domain;
using NEvo.Booking.Availability.Persistence;
using NEvo.Booking.Reservations.Contracts;
using NEvo.Messaging.Context;
using NEvo.Messaging.Events;
using static LanguageExt.Prelude;

namespace NEvo.Booking.Availability.Integration;

// What reservations no longer need. A version conflict stays an error here, so that the event is sent again (between services).
// In one host the change of the reservation is rolled back; Reservations turns the error into its own refusal. Nothing there is
// success, so an event can be repeated.

public sealed class PeriodGivenUpHandler(AvailabilityDbContext db) : IEventHandler<PeriodGivenUp>
{
    public async Task<Either<Exception, Unit>> HandleAsync(PeriodGivenUp message, IMessageContext context, CancellationToken cancellationToken)
    {
        var holdId = new HoldId(message.HoldId);
        if (await db.FindRoomOfHoldAsync(holdId, cancellationToken) is { } room)
        {
            room.GiveUp(new ReservationId(message.ReservationId), holdId);
            await db.SaveChangesAsync(cancellationToken);
        }

        return unit;
    }
}
