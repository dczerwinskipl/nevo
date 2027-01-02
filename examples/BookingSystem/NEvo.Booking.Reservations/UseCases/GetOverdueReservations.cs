using LanguageExt;
using NEvo.Authorization;
using NEvo.Booking.Reservations.Authorization;
using NEvo.Booking.Reservations.Domain;
using NEvo.Booking.Reservations.Persistence;
using NEvo.Core;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Queries;

namespace NEvo.Booking.Reservations.UseCases;

/// <summary>The reservations and changed periods whose time to confirm is over.</summary>
[RequirePermission<ReadReservations>]
public sealed record GetOverdueReservations(Guid? HotelId = null, int Skip = 0, int Take = 20) : Query<ReservationPage>;

public sealed class GetOverdueReservationsHandler(
    IAuthorizer authorizer, ReservationsDbContext db, IQueryDispatcher queries, TimeProvider clock)
    : IQueryHandler<GetOverdueReservations, ReservationPage>
{
    public Task<Either<Exception, ReservationPage>> HandleAsync(
        GetOverdueReservations query, IMessageContext context, CancellationToken cancellationToken)
    {
        // The rule is the domain's; the database filters by it, so only one page is read.
        var overdue = authorizer.VisibleReservations(db, query.HotelId).Where(Reservation.OverdueAt(clock.GetUtcNow()));
        return overdue
            .OrderBy(reservation => reservation.Period.Start)
            .ThenBy(reservation => reservation.Id)
            .Skip(Math.Max(query.Skip, 0))
            .Take(ReservationReadModel.PageSize(query.Take))
            .ToVersionedListAsync(cancellationToken)
            .BindAsync(page => overdue.CountAsync(cancellationToken)
                .BindAsync(total => queries.ToPageAsync(page, total, cancellationToken)));
    }
}
