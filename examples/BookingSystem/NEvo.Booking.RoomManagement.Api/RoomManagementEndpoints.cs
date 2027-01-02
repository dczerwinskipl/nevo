using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using NEvo.Booking.RoomManagement.UseCases;

namespace NEvo.Booking.RoomManagement;

public static class RoomManagementEndpoints
{
    /// <summary>
    /// The endpoints of RoomManagement. <c>RequireAuthorization()</c> only demands an authenticated caller (401 otherwise); what the
    /// caller may do is decided by the message and handler checks (403 / 404).
    /// </summary>
    public static IEndpointRouteBuilder MapRoomManagementEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapQueryEndpoint<GetRooms, RoomPage>("/api/room-management/rooms").RequireAuthorization();
        app.MapQueryEndpoint<GetMyRoomRights, MyRoomRights>("/api/room-management/my-rights").RequireAuthorization();
        app.MapCommandEndpoint<RegisterRoom, SavedRoom>("/api/room-management/rooms").RequireAuthorization();
        app.MapCommandEndpoint<ChangeRoom, SavedRoom>("/api/room-management/rooms/change").RequireAuthorization();
        app.MapCommandEndpoint<DeactivateRoom, SavedRoom>("/api/room-management/rooms/deactivate").RequireAuthorization();
        app.MapQueryEndpoint<GetHotels, HotelPage>("/api/room-management/hotels").RequireAuthorization();
        app.MapCommandEndpoint<AddHotel, SavedHotel>("/api/room-management/hotels").RequireAuthorization();
        app.MapCommandEndpoint<RenameHotel, SavedHotel>("/api/room-management/hotels/rename").RequireAuthorization();
        app.MapCommandEndpoint<DeleteHotel>("/api/room-management/hotels/delete").RequireAuthorization();
        return app;
    }
}
