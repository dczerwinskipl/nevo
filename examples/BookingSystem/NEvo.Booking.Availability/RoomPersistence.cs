using LanguageExt;
using Microsoft.EntityFrameworkCore;
using NEvo.Booking.Availability.Domain;
using static LanguageExt.Prelude;

namespace NEvo.Booking.Availability;

internal static class RoomPersistence
{
    /// <summary>
    /// Saves a change of a room that a command asked for. Losing against another writer of the same room stores nothing and is a
    /// refusal: it is worth repeating. A handler of an event does not use this, because there the conflict has to stay an error.
    /// </summary>
    public static async Task<Either<Exception, Unit>> SaveRoomAsync(this AvailabilityDbContext db, CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return unit;
        }
        catch (DbUpdateConcurrencyException)
        {
            return Refusals.RoomChangedMeanwhile.ToException();
        }
    }
}
