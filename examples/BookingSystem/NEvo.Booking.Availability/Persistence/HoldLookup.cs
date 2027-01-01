using Microsoft.EntityFrameworkCore;
using NEvo.Booking.Availability.Domain;

namespace NEvo.Booking.Availability.Persistence;

internal static class HoldLookup
{
    public static async Task<Room?> FindRoomOfHoldAsync(this AvailabilityDbContext db, HoldId holdId, CancellationToken cancellationToken)
    {
        var roomId = await db.Rooms
            .Where(room => room.Claims.Any(claim => claim.HoldId == holdId))
            .Select(room => (RoomId?)room.Id)
            .SingleOrDefaultAsync(cancellationToken);

        if (roomId is null)
        {
            return null;
        }

        return await db.RoomsWithClaims.SingleAsync(room => room.Id == roomId, cancellationToken);
    }
}
