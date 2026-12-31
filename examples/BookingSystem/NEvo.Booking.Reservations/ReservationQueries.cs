using LanguageExt;
using Microsoft.EntityFrameworkCore;
using NEvo.Authorization;
using NEvo.Booking.Reservations.Domain;
using NEvo.Booking.RoomManagement.Contracts;
using NEvo.Core;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Queries;

namespace NEvo.Booking.Reservations;

[RequirePermission<ReadReservations>] // no grant at all -> 403; otherwise the rows are filtered
public sealed record GetReservations(Guid? HotelId = null, int Skip = 0, int Take = 20) : Query<ReservationPage>;

/// <summary>The reservations and changed periods whose time to confirm is over.</summary>
[RequirePermission<ReadReservations>]
public sealed record GetOverdueReservations(Guid? HotelId = null, int Skip = 0, int Take = 20) : Query<ReservationPage>;

public sealed record ProposedPeriodDto(DateOnly Start, DateOnly End, DateTimeOffset ConfirmBy);

/// <param name="RoomName">Null when RoomManagement did not tell.</param>
/// <param name="ConfirmBy">Only of a pending reservation.</param>
public sealed record ReservationDto(
    Guid ReservationId, Guid HotelId, Guid RoomId, string? RoomName, DateOnly Start, DateOnly End, string Status,
    DateTimeOffset? ConfirmBy, ProposedPeriodDto? Proposal, string Version);

public sealed record ReservationPage(IReadOnlyList<ReservationDto> Items, int Total);

public sealed class GetReservationsHandler(IAuthorizer authorizer, ReservationsDbContext db, IQueryDispatcher queries)
    : IQueryHandler<GetReservations, ReservationPage>
{
    public Task<Either<Exception, ReservationPage>> HandleAsync(GetReservations query, IMessageContext context, CancellationToken cancellationToken)
    {
        var visible = authorizer.VisibleReservations(db, query.HotelId);
        return visible
            .OrderBy(reservation => reservation.Period.Start)
            .ThenBy(reservation => reservation.Id)
            .Skip(Math.Max(query.Skip, 0))
            .Take(ReservationList.PageSize(query.Take))
            .ToListAsync(cancellationToken)
            .BindAsync(page => visible.CountAsync(cancellationToken) // the total counts the same permitted rows
                .BindAsync(total => queries.ToPageAsync(page, total, cancellationToken)));
    }
}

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
            .ToListAsync(cancellationToken)
            .BindAsync(open =>
            {
                // What "overdue" means is a rule of the domain, so it is asked here and not written again as a database query.
                var now = clock.GetUtcNow();
                var overdue = open.Where(reservation => reservation.IsOverdue(now)).ToList();
                var page = overdue.Skip(Math.Max(query.Skip, 0)).Take(ReservationList.PageSize(query.Take)).ToList();
                return queries.ToPageAsync(page, overdue.Count, cancellationToken);
            });
}

internal static class ReservationList
{
    private const int MaxTake = 100;

    public static int PageSize(int take) => Math.Clamp(take, 0, MaxTake);

    public static AuthorizedQuery<Reservation> VisibleReservations(this IAuthorizer authorizer, ReservationsDbContext db, Guid? hotelId)
    {
        var visible = authorizer.For<ReadReservations>().Query(db.Reservations.AsNoTracking());
        if (hotelId is not { } id)
        {
            return visible;
        }

        var hotel = new HotelId(id);
        return visible.Where(reservation => reservation.HotelId == hotel);
    }

    /// <summary>
    /// Adds the names of the rooms, which RoomManagement knows. They are for display only, so without an answer the list shows the
    /// rooms without names.
    /// </summary>
    public static async Task<Either<Exception, ReservationPage>> ToPageAsync(
        this IQueryDispatcher queries, IReadOnlyList<Reservation> reservations, int total, CancellationToken cancellationToken)
    {
        var names = await queries.RoomNamesAsync(reservations.Select(r => r.RoomId.Value).Distinct().ToList(), cancellationToken);
        return new ReservationPage(reservations.Select(reservation => ToDto(reservation, names)).ToList(), total);
    }

    private static async Task<IReadOnlyDictionary<Guid, string>> RoomNamesAsync(
        this IQueryDispatcher queries, IReadOnlyList<Guid> roomIds, CancellationToken cancellationToken)
    {
        if (roomIds.Count == 0)
        {
            return new Dictionary<Guid, string>();
        }

        var answer = await queries.DispatchAsync(new GetRoomNames(roomIds), cancellationToken);
        return answer.Match(
            Right: rooms => rooms.ToDictionary(room => room.RoomId, room => room.Name),
            Left: _ => new Dictionary<Guid, string>());
    }

    private static ReservationDto ToDto(Reservation reservation, IReadOnlyDictionary<Guid, string> names) => new(
        reservation.Id.Value,
        reservation.HotelId.Value,
        reservation.RoomId.Value,
        names.GetValueOrDefault(reservation.RoomId.Value),
        reservation.Period.Start,
        reservation.Period.End,
        reservation.Status.ToString(),
        reservation.Status == ReservationStatus.Pending ? reservation.ConfirmBy : null,
        reservation.Proposal is { } proposal
            ? new ProposedPeriodDto(proposal.Period.Start, proposal.Period.End, proposal.ConfirmBy)
            : null,
        reservation.Version.ToString("N"));
}
