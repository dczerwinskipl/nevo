using LanguageExt;
using Microsoft.EntityFrameworkCore;
using NEvo.Authorization;
using NEvo.Booking.Reservations.Domain;
using NEvo.Core;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Queries;

using NEvo.Booking.Reservations.Authorization;
using NEvo.Booking.Reservations.Persistence;

namespace NEvo.Booking.Reservations.UseCases;

[RequirePermission<ReadReservations>]
public sealed record GetReservation(Guid ReservationId) : Query<ReservationDto>;

public sealed class GetReservationHandler(IAuthorizer authorizer, ReservationsDbContext db, IQueryDispatcher queries)
    : IQueryHandler<GetReservation, ReservationDto>
{
    public Task<Either<Exception, ReservationDto>> HandleAsync(
        GetReservation query, IMessageContext context, CancellationToken cancellationToken)
    {
        var id = new ReservationId(query.ReservationId);
        return authorizer.VisibleReservations(db, hotelId: null)
            .Where(reservation => reservation.Id == id)
            .Select(reservation => new VersionedReservation(reservation, EF.Property<Guid>(reservation, "Version")))
            .SingleOrNoneAsync(cancellationToken)
            .RequireSome(() => new ReservationNotFoundException(query.ReservationId))
            .BindAsync(reservation => queries.ToPageAsync([reservation], total: 1, cancellationToken))
            .MapAsync(page => page.Items[0]);
    }
}
