using Microsoft.AspNetCore.Builder;
using NEvo.Booking.Availability;

namespace Microsoft.AspNetCore.Routing;

public static class AvailabilityRoutes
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
