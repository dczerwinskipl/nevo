using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using NEvo.Booking.Reservations;
using NEvo.Messaging.Cqrs.Queries;

namespace Microsoft.AspNetCore.Routing;

public static class ReservationRoutes
{
    /// <summary>The endpoints of the users of Reservations.</summary>
    public static IEndpointRouteBuilder MapReservationEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapQueryEndpoint<GetReservations, ReservationPage>("/api/reservations").RequireAuthorization();
        app.MapQueryEndpoint<GetOverdueReservations, ReservationPage>("/api/reservations/overdue").RequireAuthorization();
        // Not MapQueryEndpoint: it cannot take a message without parameters (docs/project/known-issues.md).
        app.MapGet("/api/reservations/my-rights", async (IQueryDispatcher queries, CancellationToken cancellationToken) =>
            TypedResults.Ok((await queries.DispatchAsync(new GetMyReservationRights(), cancellationToken))
                .Match(value => value, error => throw error))).RequireAuthorization();
        app.MapCommandEndpoint<ReserveRoom>("/api/reservations").RequireAuthorization();
        app.MapCommandEndpoint<ChangeReservationPeriod>("/api/reservations/change-period").RequireAuthorization();
        app.MapCommandEndpoint<WithdrawPeriodChange>("/api/reservations/withdraw-change").RequireAuthorization();
        app.MapCommandEndpoint<ConfirmReservation>("/api/reservations/confirm").RequireAuthorization();
        app.MapCommandEndpoint<CancelReservation>("/api/reservations/cancel").RequireAuthorization();
        return app;
    }
}
