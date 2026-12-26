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
        app.MapQueryEndpoint<GetRooms, RoomPage>("/api/rooms").RequireAuthorization();
        app.MapCommandEndpoint<RegisterRoom>("/api/rooms").RequireAuthorization();
        app.MapCommandEndpoint<ChangeRoom>("/api/rooms/change").RequireAuthorization();
        app.MapCommandEndpoint<DeactivateRoom>("/api/rooms/deactivate").RequireAuthorization();
        return app;
    }
}
