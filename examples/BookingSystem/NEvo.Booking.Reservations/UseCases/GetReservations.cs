using LanguageExt;
using NEvo.Authorization;
using NEvo.Core;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Queries;

using NEvo.Booking.Reservations.Authorization;
using NEvo.Booking.Reservations.Persistence;

namespace NEvo.Booking.Reservations.UseCases;

[RequirePermission<ReadReservations>] // no grant at all -> 403; otherwise the rows are filtered
public sealed record GetReservations(Guid? HotelId = null, int Skip = 0, int Take = 20) : Query<ReservationPage>;

public sealed class GetReservationsHandler(IAuthorizer authorizer, ReservationsDbContext db, IQueryDispatcher queries)
    : IQueryHandler<GetReservations, ReservationPage>
{
    public Task<Either<Exception, ReservationPage>> HandleAsync(
        GetReservations query, IMessageContext context, CancellationToken cancellationToken)
    {
        var visible = authorizer.VisibleReservations(db, query.HotelId);
        return visible
            .OrderBy(reservation => reservation.Period.Start)
            .ThenBy(reservation => reservation.Id)
            .Skip(Math.Max(query.Skip, 0))
            .Take(ReservationReadModel.PageSize(query.Take))
            .ToVersionedListAsync(cancellationToken)
            .BindAsync(page => visible.CountAsync(cancellationToken) // the total counts the same permitted rows
                .BindAsync(total => queries.ToPageAsync(page, total, cancellationToken)));
    }
}
