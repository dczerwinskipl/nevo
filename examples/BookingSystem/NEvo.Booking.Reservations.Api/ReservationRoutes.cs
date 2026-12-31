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
        app.MapQueryEndpoint<FindReservations, ReservationPage>("/api/reservations/find")
            .AddEndpointFilter(RefuseUnknownViewAsync)
            .RequireAuthorization();
        // The constraint: a last part that is not an id is 404, and no fixed path above is read as one.
        app.MapQueryEndpoint<GetReservation, ReservationDto>("/api/reservations/{reservationId:guid}").RequireAuthorization();
        app.MapUserOperation<ReserveRoom, ReservationsDbContext>("/api/reservations",
            (access, command, ct) => access.CreationAsync(command, ct));
        app.MapUserOperation<ChangeReservationPeriod, ReservationsDbContext>("/api/reservations/change-period",
            (access, command, ct) => access.ReservationAsync(command.ReservationId, ct));
        app.MapUserOperation<WithdrawPeriodChange, ReservationsDbContext>("/api/reservations/withdraw-change",
            (access, command, ct) => access.ReservationAsync(command.ReservationId, ct));
        app.MapUserOperation<ConfirmReservation, ReservationsDbContext>("/api/reservations/confirm",
            (access, command, ct) => access.ReservationAsync(command.ReservationId, ct));
        app.MapUserOperation<CancelReservation, ReservationsDbContext>("/api/reservations/cancel",
            (access, command, ct) => access.ReservationAsync(command.ReservationId, ct));
        return app;
    }

    /// <summary>A view is one of the names as they are written. The binding of an enum also takes numbers and other letters.</summary>
    private static async ValueTask<object?> RefuseUnknownViewAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next) =>
        Enum.GetNames<ReservationView>().Contains(context.HttpContext.Request.Query["view"].ToString(), StringComparer.Ordinal)
            ? await next(context)
            : TypedResults.Problem(detail: "Unknown view.", statusCode: StatusCodes.Status400BadRequest);
}
