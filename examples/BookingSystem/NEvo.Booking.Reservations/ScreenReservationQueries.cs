using System.Text.Json.Serialization;
using LanguageExt;
using Microsoft.EntityFrameworkCore;
using NEvo.Authorization;
using NEvo.Booking.Reservations.Domain;
using NEvo.Core;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Queries;
using NEvo.Messaging.Ddd;

namespace NEvo.Booking.Reservations;

/// <summary>Which reservations of a hotel a place on the screen shows.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ReservationView>))]
public enum ReservationView
{
    /// <summary>Not cancelled and not over, the nearest arrival first.</summary>
    Current,

    /// <summary>
    /// Waiting for a confirmation, whatever the days are: first those that still have time, the shortest first, then those that
    /// ran out, the last one first.
    /// </summary>
    Waiting,

    /// <summary>Cancelled or over, the latest first.</summary>
    Past
}

/// <summary>The reservations of one hotel for a screen.</summary>
/// <param name="Start">With <paramref name="End"/>: only those with a night in this period, of their own or the proposed one.</param>
[RequirePermission<ReadReservations>]
public sealed record FindReservations(
    Guid HotelId, ReservationView View, Guid? RoomId = null, DateOnly? Start = null, DateOnly? End = null, int Skip = 0, int Take = 20)
    : Query<ReservationPage>;

[RequirePermission<ReadReservations>]
public sealed record GetReservation(Guid ReservationId) : Query<ReservationDto>;

public sealed class FindReservationsHandler(IAuthorizer authorizer, ReservationsDbContext db, IQueryDispatcher queries, TimeProvider clock)
    : IQueryHandler<FindReservations, ReservationPage>
{
    public Task<Either<Exception, ReservationPage>> HandleAsync(
        FindReservations query, IMessageContext context, CancellationToken cancellationToken)
    {
        var found = authorizer.VisibleReservations(db, query.HotelId);
        if (query.RoomId is { } id)
        {
            var roomId = new RoomId(id);
            found = found.Where(reservation => reservation.RoomId == roomId);
        }

        if (query.Start is null && query.End is null)
        {
            return PageAsync(found, query, cancellationToken);
        }

        // One day without the other is no period.
        if (query.Start is not { } start || query.End is not { } end)
        {
            return Task.FromResult<Either<Exception, ReservationPage>>(Refusals.InvalidPeriod.ToException());
        }

        return Period.Create(start, end).Match(
            Right: period => PageAsync(WithANightIn(found, period), query, cancellationToken),
            Left: refusal => Task.FromResult<Either<Exception, ReservationPage>>(refusal.ToException()));
    }

    private static AuthorizedQuery<Reservation> WithANightIn(AuthorizedQuery<Reservation> reservations, Period period)
    {
        var (start, end) = (period.Start, period.End);
        return reservations.Where(reservation =>
            (reservation.Period.Start < end && reservation.Period.End > start)
            || (reservation.Proposal != null && reservation.Proposal.Period.Start < end && reservation.Proposal.Period.End > start));
    }

    private Task<Either<Exception, ReservationPage>> PageAsync(
        AuthorizedQuery<Reservation> found, FindReservations query, CancellationToken cancellationToken)
    {
        // Read once, so that "today" and "now" are the same moment for every row.
        var now = clock.GetUtcNow();
        var today = DateOnly.FromDateTime(now.UtcDateTime);
        return query.View switch
        {
            ReservationView.Current => PageInDatabaseAsync(
                found.Where(reservation => reservation.Status != ReservationStatus.Cancelled && reservation.Period.End > today),
                current => current.OrderBy(reservation => reservation.Period.Start).ThenBy(reservation => reservation.Id),
                query,
                cancellationToken),
            ReservationView.Past => PageInDatabaseAsync(
                found.Where(reservation => reservation.Status == ReservationStatus.Cancelled || reservation.Period.End <= today),
                past => past.OrderByDescending(reservation => reservation.Period.Start).ThenBy(reservation => reservation.Id),
                query,
                cancellationToken),
            ReservationView.Waiting => WaitingPageAsync(found, now, query, cancellationToken),
            _ => throw new ArgumentOutOfRangeException(nameof(query), query.View, "Unknown view.")
        };
    }

    private Task<Either<Exception, ReservationPage>> PageInDatabaseAsync(
        AuthorizedQuery<Reservation> view, Func<AuthorizedQuery<Reservation>, AuthorizedQuery<Reservation>> order, FindReservations query,
        CancellationToken cancellationToken) =>
        order(view)
            .Skip(Math.Max(query.Skip, 0))
            .Take(ReservationList.PageSize(query.Take))
            .ToListAsync(cancellationToken)
            .BindAsync(page => view.CountAsync(cancellationToken)
                .BindAsync(total => queries.ToPageAsync(page, total, cancellationToken)));

    /// <summary>
    /// Sorted in memory, as the overdue list is: the time that counts is in one of two columns and the order turns at now. A hotel
    /// has few open reservations, because reception cancels what ran out.
    /// </summary>
    private Task<Either<Exception, ReservationPage>> WaitingPageAsync(
        AuthorizedQuery<Reservation> found, DateTimeOffset now, FindReservations query, CancellationToken cancellationToken) =>
        // A cancelled reservation has no proposal.
        found.Where(reservation => reservation.Status == ReservationStatus.Pending || reservation.Proposal != null)
            .ToListAsync(cancellationToken)
            .BindAsync(open =>
            {
                var stillHaveTime = open.Where(reservation => WaitsUntil(reservation) > now)
                    .OrderBy(WaitsUntil)
                    .ThenBy(reservation => reservation.Id.Value);
                var ranOut = open.Where(reservation => WaitsUntil(reservation) <= now)
                    .OrderByDescending(WaitsUntil)
                    .ThenBy(reservation => reservation.Id.Value);

                var page = stillHaveTime.Concat(ranOut)
                    .Skip(Math.Max(query.Skip, 0))
                    .Take(ReservationList.PageSize(query.Take))
                    .ToList();
                return queries.ToPageAsync(page, open.Count, cancellationToken);
            });

    private static DateTimeOffset WaitsUntil(Reservation reservation) => reservation.Proposal?.ConfirmBy ?? reservation.ConfirmBy;
}

public sealed class GetReservationHandler(IAuthorizer authorizer, ReservationsDbContext db, IQueryDispatcher queries)
    : IQueryHandler<GetReservation, ReservationDto>
{
    public Task<Either<Exception, ReservationDto>> HandleAsync(
        GetReservation query, IMessageContext context, CancellationToken cancellationToken)
    {
        var id = new ReservationId(query.ReservationId);
        return authorizer.VisibleReservations(db, hotelId: null)
            .Where(reservation => reservation.Id == id)
            .SingleOrNoneAsync(cancellationToken)
            .RequireSome(() => new ReservationNotFoundException(query.ReservationId))
            .BindAsync(reservation => queries.ToPageAsync([reservation], total: 1, cancellationToken))
            .MapAsync(page => page.Items[0]);
    }
}
