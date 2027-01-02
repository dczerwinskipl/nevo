using LanguageExt;
using Microsoft.EntityFrameworkCore;
using NEvo.Booking.Reservations.Domain;
using NEvo.Booking.Reservations.UseCases;
using static LanguageExt.Prelude;

namespace NEvo.Booking.Reservations.Persistence;

/// <summary>
/// Loads a reservation by its id and claimed hotel. The pipeline checks permission on the hotel the command names,
/// which is only a caller claim (R50): filtering by both ensures a caller with rights for hotel B gets 404 for a
/// reservation in hotel A.
/// </summary>
internal static class ReservationLookup
{
    public static async Task<Either<Exception, Reservation>> FindInHotelAsync(
        this ReservationsDbContext db, Guid hotelId, Guid reservationId, CancellationToken cancellationToken)
    {
        var id = new ReservationId(reservationId);
        var hotel = new HotelId(hotelId);
        var reservation = await db.Reservations.SingleOrDefaultAsync(
            x => x.Id == id && x.HotelId == hotel, cancellationToken);
        return reservation is null
            ? Left<Exception, Reservation>(new ReservationNotFoundException(reservationId))
            : Right<Exception, Reservation>(reservation);
    }
}
