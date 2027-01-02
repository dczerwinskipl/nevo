using LanguageExt;
using static LanguageExt.Prelude;

namespace NEvo.Booking.Availability.Persistence;

internal static class RoomPersistence
{
    /// <summary>
    /// Saves a change of a room. Losing against another writer of the same room stores nothing. NEvo answers that conflict with 409
    /// and its general code, so there is nothing to catch here.
    /// </summary>
    public static async Task<Either<Exception, Unit>> SaveRoomAsync(this AvailabilityDbContext db, CancellationToken cancellationToken)
    {
        await db.SaveChangesAsync(cancellationToken);
        return unit;
    }
}
