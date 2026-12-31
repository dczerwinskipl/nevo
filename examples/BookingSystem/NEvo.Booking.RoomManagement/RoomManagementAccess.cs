using LanguageExt;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NEvo.Audit;
using NEvo.Authorization;
using static LanguageExt.Prelude;
using Access = (System.Guid? Hotel, System.Func<System.Guid, System.Threading.CancellationToken, System.Threading.Tasks.Task<bool>> Allowed);

namespace NEvo.Booking.RoomManagement;

internal static class RoomManagementAccess
{
    internal static async Task<Access> RegisterRoomAsync(this IServiceProvider services, RegisterRoom command, CancellationToken ct)
    {
        await EnsureAllowedAsync<ManageRooms>(services, command.HotelId, "rooms.register", ct);
        return (command.HotelId, (hotel, token) => AllowedAsync<ManageRooms>(services, hotel, token));
    }

    internal static async Task<Access> RoomAsync(this IServiceProvider services, Guid id, string operation, CancellationToken ct)
    {
        var permission = services.GetRequiredService<IAuthorizer>().For<ManageRooms>();
        await EnsureGrantedAsync(services, permission.EnsureGrantedAsync(ct), operation, ct);
        var db = services.GetRequiredService<RoomManagementDbContext>();
        var result = await permission.Query(db.Rooms.AsNoTracking())
            .Where(x => x.Id == id).SingleOrNoneAsync(ct);
        var found = result.Match(value => value, error => throw error);
        Guid? hotel = found.IsSome ? found.Match(x => x.HotelId, () => Guid.Empty) : null;
        return (hotel, (recorded, token) => AllowedAsync<ManageRooms>(services, recorded, token));
    }

    internal static async Task<Access> AddHotelAsync(this IServiceProvider services, AddHotel command, CancellationToken ct)
    {
        await EnsureAllowedAsync<ManageHotels>(services, command.HotelId, "hotels.add", ct);
        return (command.HotelId, (hotel, token) => AllowedAsync<ManageHotels>(services, hotel, token));
    }

    internal static async Task<Access> HotelAsync(this IServiceProvider services, Guid id, string operation, CancellationToken ct)
    {
        var permission = services.GetRequiredService<IAuthorizer>().For<ManageHotels>();
        await EnsureGrantedAsync(services, permission.EnsureGrantedAsync(ct), operation, ct);
        var db = services.GetRequiredService<RoomManagementDbContext>();
        var result = await permission.Query(db.Hotels.AsNoTracking())
            .Where(x => x.Id == id).SingleOrNoneAsync(ct);
        var found = result.Match(value => value, error => throw error);
        Guid? hotel = found.IsSome ? found.Match(x => x.Id, () => Guid.Empty) : null;
        return (hotel, (recorded, token) => AllowedAsync<ManageHotels>(services, recorded, token));
    }

    private static async Task EnsureGrantedAsync(
        IServiceProvider services, Task<Either<Exception, Unit>> check, string operation, CancellationToken ct)
    {
        var granted = await check;
        if (granted.IsLeft)
        {
            var error = granted.Match(_ => throw new InvalidOperationException(), e => e);
            await AuditDeniedAsync(services, operation, error, ct);
            throw error;
        }
    }

    private static async Task EnsureAllowedAsync<TPermission>(
        IServiceProvider services, Guid hotelId, string operation, CancellationToken ct)
        where TPermission : IPermissionDefinition
    {
        if (!await AllowedAsync<TPermission>(services, hotelId, ct))
        {
            var error = new UnauthorizedAccessException();
            await AuditDeniedAsync(services, operation, error, ct);
            throw error;
        }
    }

    private static async Task AuditDeniedAsync(IServiceProvider services, string operation, Exception denial, CancellationToken ct)
    {
        if (services.GetService<IAuditedExecutor>() is { } audited)
            await audited.ExecuteAsync<Unit>(operation, _ => Task.FromResult(Left<Exception, Unit>(denial)), ct);
    }

    private static async Task<bool> AllowedAsync<TPermission>(IServiceProvider services, Guid hotelId, CancellationToken ct)
        where TPermission : IPermissionDefinition =>
        (await services.GetRequiredService<IAuthorizer>().For<TPermission>()
            .IsAllowedAsync(new RoomManagementScope(hotelId), ct))
            .Match(value => value, error => throw error);
}
