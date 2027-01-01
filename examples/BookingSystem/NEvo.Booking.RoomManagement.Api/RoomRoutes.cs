using Microsoft.AspNetCore.Builder;
using NEvo.Booking.RoomManagement;

namespace Microsoft.AspNetCore.Routing;

public static class RoomRoutes
{
    /// <summary>
    /// The endpoints of RoomManagement. <c>RequireAuthorization()</c> only demands an authenticated caller (401 otherwise); what the
    /// caller may do is decided by the message and handler checks (403 / 404).
    /// </summary>
    public static IEndpointRouteBuilder MapRoomManagementEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapQueryEndpoint<GetRooms, RoomPage>("/api/room-management/rooms").RequireAuthorization();
        app.MapQueryEndpoint<GetMyRoomRights, MyRoomRights>("/api/room-management/my-rights").RequireAuthorization();
        app.MapUserOperation<RegisterRoom, RoomManagementDbContext>("/api/room-management/rooms",
            (access, command, ct) => access.RegisterRoomAsync(command, ct));
        app.MapUserOperation<ChangeRoom, RoomManagementDbContext>("/api/room-management/rooms/change",
            (access, command, ct) => access.RoomAsync(command.RoomId, "rooms.change", ct));
        app.MapUserOperation<DeactivateRoom, RoomManagementDbContext>("/api/room-management/rooms/deactivate",
            (access, command, ct) => access.RoomAsync(command.RoomId, "rooms.deactivate", ct));
        app.MapQueryEndpoint<GetHotels, HotelPage>("/api/room-management/hotels").RequireAuthorization();
        app.MapUserOperation<AddHotel, RoomManagementDbContext>("/api/room-management/hotels",
            (access, command, ct) => access.AddHotelAsync(command, ct));
        app.MapUserOperation<RenameHotel, RoomManagementDbContext>("/api/room-management/hotels/rename",
            (access, command, ct) => access.HotelAsync(command.HotelId, "hotels.rename", ct));
        app.MapUserOperation<DeleteHotel, RoomManagementDbContext>("/api/room-management/hotels/delete",
            (access, command, ct) => access.HotelAsync(command.HotelId, "hotels.delete", ct));
        return app;
    }
}
