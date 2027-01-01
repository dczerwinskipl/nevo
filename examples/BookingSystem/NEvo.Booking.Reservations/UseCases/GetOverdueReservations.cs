using LanguageExt;
using NEvo.Authorization;
using NEvo.Booking.Reservations.Domain;
using NEvo.Core;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Queries;

using NEvo.Booking.Reservations.Authorization;
using NEvo.Booking.Reservations.Persistence;

namespace NEvo.Booking.Reservations.UseCases;

/// <summary>The reservations and changed periods whose time to confirm is over.</summary>
[RequirePermission<ReadReservations>]
public sealed record GetOverdueReservations(Guid? HotelId = null, int Skip = 0, int Take = 20) : Query<ReservationPage>;

public sealed class GetOverdueReservationsHandler(
    IAuthorizer authorizer, ReservationsDbContext db, IQueryDispatcher queries, TimeProvider clock)
    : IQueryHandler<GetOverdueReservations, ReservationPage>
{
    public Task<Either<Exception, ReservationPage>> HandleAsync(
        GetOverdueReservations query, IMessageContext context, CancellationToken cancellationToken) =>
        authorizer.VisibleReservations(db, query.HotelId)
            // Only these can be overdue: a cancelled reservation has no proposal.
            .Where(reservation => reservation.Status == ReservationStatus.Pending || reservation.Proposal != null)
            .OrderBy(reservation => reservation.Period.Start)
            .ThenBy(reservation => reservation.Id)
            .ToVersionedListAsync(cancellationToken)
            .BindAsync(open =>
            {
                // What "overdue" means is a rule of the domain, so it is asked here and not written again as a database query.
                var now = clock.GetUtcNow();
                var overdue = open.Where(item => item.Reservation.IsOverdue(now)).ToList();
                var page = overdue.Skip(Math.Max(query.Skip, 0)).Take(ReservationReadModel.PageSize(query.Take)).ToList();
                return queries.ToPageAsync(page, overdue.Count, cancellationToken);
            });
}
