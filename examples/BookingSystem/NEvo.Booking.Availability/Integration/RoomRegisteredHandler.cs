using LanguageExt;
using Microsoft.EntityFrameworkCore;
using NEvo.Booking.Availability.Domain;
using NEvo.Booking.Availability.Persistence;
using NEvo.Booking.RoomManagement.Contracts;
using NEvo.Messaging.Context;
using NEvo.Messaging.Events;
using static LanguageExt.Prelude;

namespace NEvo.Booking.Availability.Integration;

// The module keeps its own list of rooms from the events of RoomManagement. A version conflict stays an error here, so that the
// event is sent again (between services). In one host the change of RoomManagement is rolled back; RoomManagement turns the
// error into its own refusal.

public sealed class RoomRegisteredHandler(AvailabilityDbContext db) : IEventHandler<RoomRegistered>
{
    public async Task<Either<Exception, Unit>> HandleAsync(RoomRegistered message, IMessageContext context, CancellationToken cancellationToken)
    {
        var roomId = new RoomId(message.RoomId);
        if (!await db.Rooms.AnyAsync(room => room.Id == roomId, cancellationToken))
        {
            db.Rooms.Add(Room.Register(roomId, new HotelId(message.HotelId)));
            await db.SaveChangesAsync(cancellationToken);
        }

        return unit;
    }
}
