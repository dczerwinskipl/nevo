using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using NEvo.Booking.RoomManagement;
using NEvo.Messaging.Cqrs.Queries;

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
        // Not MapQueryEndpoint: it cannot take a message without parameters (docs/project/known-issues.md).
        app.MapGet("/api/rooms/my-rights", async (IQueryDispatcher queries, CancellationToken cancellationToken) =>
            TypedResults.Ok((await queries.DispatchAsync(new GetMyRoomRights(), cancellationToken))
                .Match(value => value, error => throw error))).RequireAuthorization();
        app.MapCommandEndpoint<RegisterRoom>("/api/rooms").RequireAuthorization();
        app.MapCommandEndpoint<ChangeRoom>("/api/rooms/change").RequireAuthorization();
        app.MapCommandEndpoint<DeactivateRoom>("/api/rooms/deactivate").RequireAuthorization();
        app.MapQueryEndpoint<GetHotels, HotelPage>("/api/hotels").RequireAuthorization();
        app.MapCommandEndpoint<AddHotel>("/api/hotels").RequireAuthorization();
        app.MapCommandEndpoint<RenameHotel>("/api/hotels/rename").RequireAuthorization();
        app.MapCommandEndpoint<DeleteHotel>("/api/hotels/delete").RequireAuthorization();
        return app;
    }
}
