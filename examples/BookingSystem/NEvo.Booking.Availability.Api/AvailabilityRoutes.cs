using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using NEvo.Booking.Availability;
using NEvo.Messaging.Cqrs.Queries;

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
        // Not MapQueryEndpoint: it cannot take a message without parameters (docs/project/known-issues.md).
        app.MapGet("/api/availability/my-rights", async (IQueryDispatcher queries, CancellationToken cancellationToken) =>
            TypedResults.Ok((await queries.DispatchAsync(new GetMyAvailabilityRights(), cancellationToken))
                .Match(value => value, error => throw error))).RequireAuthorization();
        app.MapCommandEndpoint<PlanMaintenance>("/api/availability/maintenance").RequireAuthorization();
        app.MapCommandEndpoint<ChangeMaintenance>("/api/availability/maintenance/change").RequireAuthorization();
        app.MapCommandEndpoint<CompleteMaintenance>("/api/availability/maintenance/complete").RequireAuthorization();
        app.MapCommandEndpoint<CancelMaintenance>("/api/availability/maintenance/cancel").RequireAuthorization();
        return app;
    }
}
