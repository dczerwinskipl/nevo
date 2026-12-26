using LanguageExt;
using Microsoft.EntityFrameworkCore;
using NEvo.Booking.Availability.Domain;
using NEvo.Booking.RoomManagement.Contracts;
using NEvo.Messaging.Context;
using NEvo.Messaging.Events;
using static LanguageExt.Prelude;

namespace NEvo.Booking.Availability;

// The module keeps its own list of rooms from the events of RoomManagement. A version conflict stays an error here, so that the
// event is sent again (between services). In one host the change of RoomManagement is rolled back; RoomManagement turns the
// error into its own refusal.

public sealed class RoomRegisteredHandler(AvailabilityDbContext db) : IEventHandler<RoomRegistered>
{
    public async Task<Either<Exception, Unit>> HandleAsync(RoomRegistered message, IMessageContext context, CancellationToken cancellationToken)
    {
        if (!await db.Rooms.AnyAsync(room => room.Id == message.RoomId, cancellationToken))
        {
            db.Rooms.Add(Room.Register(message.RoomId, message.HotelId));
            await db.SaveChangesAsync(cancellationToken);
        }

        return unit;
    }
}

public sealed class RoomDeactivatedHandler(AvailabilityDbContext db) : IEventHandler<RoomDeactivated>
{
    public async Task<Either<Exception, Unit>> HandleAsync(RoomDeactivated message, IMessageContext context, CancellationToken cancellationToken)
    {
        var room = await db.RoomsWithClaims.SingleOrDefaultAsync(x => x.Id == message.RoomId, cancellationToken);
        if (room is null)
        {
            // Not heard of yet: it is remembered as inactive, so that a registration which arrives later does not open it.
            room = Room.Register(message.RoomId, message.HotelId);
            db.Rooms.Add(room);
        }

        room.Deactivate();
        await db.SaveChangesAsync(cancellationToken);
        return unit;
    }
}
