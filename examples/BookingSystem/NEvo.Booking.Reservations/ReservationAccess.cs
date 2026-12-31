using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NEvo.Authorization;
using NEvo.Booking.Reservations.Domain;
using Access = (System.Guid? Hotel, System.Func<System.Guid, System.Threading.CancellationToken, System.Threading.Tasks.Task<bool>> Allowed);

namespace NEvo.Booking.Reservations;

internal static class ReservationAccess
{
    internal static async Task<Access> CreationAsync(this IServiceProvider services, ReserveRoom command, CancellationToken ct)
    {
        if (!await AllowedAsync(services, command.HotelId, ct))
            throw new UnauthorizedAccessException();
        return (command.HotelId, (hotel, token) => AllowedAsync(services, hotel, token));
    }

    private static async Task<bool> AllowedAsync(IServiceProvider services, Guid hotelId, CancellationToken ct) =>
        (await services.GetRequiredService<IAuthorizer>().For<ManageReservations>()
            .IsAllowedAsync(new ReservationScope(hotelId), ct))
            .Match(value => value, error => throw error);

    internal static async Task<Access> ReservationAsync(this IServiceProvider services, Guid id, CancellationToken ct)
    {
        var permission = services.GetRequiredService<IAuthorizer>().For<ManageReservations>();
        (await permission.EnsureGrantedAsync(ct)).Match(value => value, error => throw error);
        var db = services.GetRequiredService<ReservationsDbContext>();
        var result = await permission.Query(db.Reservations.AsNoTracking())
            .Where(x => x.Id == new ReservationId(id)).SingleOrNoneAsync(ct);
        var found = result.Match(value => value, error => throw error);
        Guid? hotel = found.IsSome ? found.Match(x => x.HotelId.Value, () => Guid.Empty) : null;
        return (hotel, (recorded, token) => AllowedAsync(services, recorded, token));
    }
}
