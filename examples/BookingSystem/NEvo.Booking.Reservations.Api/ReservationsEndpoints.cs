using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using NEvo.Booking.Reservations.UseCases;

namespace NEvo.Booking.Reservations;

public static class ReservationsEndpoints
{
    /// <summary>The endpoints of the users of Reservations.</summary>
    public static IEndpointRouteBuilder MapReservationsEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapQueryEndpoint<GetReservations, ReservationPage>("/api/reservations").RequireAuthorization();
        app.MapQueryEndpoint<GetOverdueReservations, ReservationPage>("/api/reservations/overdue").RequireAuthorization();
        app.MapQueryEndpoint<GetMyReservationRights, MyReservationRights>("/api/reservations/my-rights").RequireAuthorization();
        app.MapQueryEndpoint<FindReservations, ReservationPage>("/api/reservations/find")
            .AddEndpointFilter(RefuseUnknownViewAsync)
            .RequireAuthorization();
        // The constraint: a last part that is not an id is 404, and no fixed path above is read as one.
        app.MapQueryEndpoint<GetReservation, ReservationDto>("/api/reservations/{reservationId:guid}").RequireAuthorization();
        app.MapCommandEndpoint<ReserveRoom, SavedReservation>("/api/reservations").RequireAuthorization();
        app.MapCommandEndpoint<ReserveAgain, SavedReservation>("/api/reservations/reserve-again").RequireAuthorization();
        app.MapCommandEndpoint<ChangeReservationPeriod, SavedReservation>("/api/reservations/change-period").RequireAuthorization();
        app.MapCommandEndpoint<WithdrawPeriodChange, SavedReservation>("/api/reservations/withdraw-change").RequireAuthorization();
        app.MapCommandEndpoint<ConfirmReservation, SavedReservation>("/api/reservations/confirm").RequireAuthorization();
        app.MapCommandEndpoint<CancelReservation, SavedReservation>("/api/reservations/cancel").RequireAuthorization();
        return app;
    }

    /// <summary>A view is one of the names as they are written. The binding of an enum also takes numbers and other letters.</summary>
    private static async ValueTask<object?> RefuseUnknownViewAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next) =>
        Enum.GetNames<ReservationView>().Contains(context.HttpContext.Request.Query["view"].ToString(), StringComparer.Ordinal)
            ? await next(context)
            : TypedResults.Problem(detail: "Unknown view.", statusCode: StatusCodes.Status400BadRequest);
}
