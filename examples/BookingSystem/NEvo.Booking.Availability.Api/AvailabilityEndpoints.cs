using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using NEvo.Booking.Availability.UseCases;

namespace NEvo.Booking.Availability;

public static class AvailabilityEndpoints
{
    /// <summary>
    /// The endpoints of the users of Availability. The commands of other modules (<c>HoldRoom</c>, <c>ConfirmClaim</c>,
    /// <c>ReleaseHold</c>) have none.
    /// </summary>
    public static IEndpointRouteBuilder MapAvailabilityEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapQueryEndpoint<GetFreeRooms, FreeRooms>("/api/availability/free-rooms").RequireAuthorization();
        app.MapQueryEndpoint<GetMyAvailabilityRights, MyAvailabilityRights>("/api/availability/my-rights").RequireAuthorization();
        app.MapCommandEndpoint<PlanMaintenance>("/api/availability/maintenance").RequireAuthorization();
        app.MapCommandEndpoint<ChangeMaintenance>("/api/availability/maintenance/change").RequireAuthorization();
        app.MapCommandEndpoint<CompleteMaintenance>("/api/availability/maintenance/complete").RequireAuthorization();
        app.MapCommandEndpoint<CancelMaintenance>("/api/availability/maintenance/cancel").RequireAuthorization();
        return app;
    }
}
