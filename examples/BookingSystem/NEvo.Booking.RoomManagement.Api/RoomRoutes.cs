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
        app.MapQueryEndpoint<GetRooms, RoomPage>("/api/room-management/rooms").RequireAuthorization();
        // Not MapQueryEndpoint: it cannot take a message without parameters (docs/project/known-issues.md).
        app.MapGet("/api/room-management/my-rights", async (IQueryDispatcher queries, CancellationToken cancellationToken) =>
            TypedResults.Ok((await queries.DispatchAsync(new GetMyRoomRights(), cancellationToken))
                .Match(value => value, error => throw error))).RequireAuthorization();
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
