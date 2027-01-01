using LanguageExt;
using Microsoft.EntityFrameworkCore;
using NEvo.Authorization;
using NEvo.Booking.Reservations.Domain;
using NEvo.Booking.RoomManagement.Contracts;
using NEvo.Messaging.Cqrs.Queries;

using NEvo.Booking.Reservations.Authorization;
using NEvo.Booking.Reservations.Persistence;

namespace NEvo.Booking.Reservations.UseCases;

public sealed record ProposedPeriodDto(DateOnly Start, DateOnly End, DateTimeOffset ConfirmBy);

/// <param name="RoomName">Null when RoomManagement did not tell.</param>
/// <param name="ConfirmBy">Only of a pending reservation.</param>
public sealed record ReservationDto(
    Guid ReservationId, Guid HotelId, Guid RoomId, string? RoomName, DateOnly Start, DateOnly End, string Status,
    DateTimeOffset? ConfirmBy, ProposedPeriodDto? Proposal, string Version);

public sealed record ReservationPage(IReadOnlyList<ReservationDto> Items, int Total);

internal sealed record VersionedReservation(Reservation Reservation, Guid Version);

internal static class ReservationReadModel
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

    public static Task<Either<Exception, IReadOnlyList<VersionedReservation>>> ToVersionedListAsync(
        this AuthorizedQuery<Reservation> query, CancellationToken cancellationToken) =>
        query.Select(reservation => new VersionedReservation(reservation, EF.Property<Guid>(reservation, "Version")))
            .ToListAsync(cancellationToken);

    /// <summary>
    /// Adds the names of the rooms, which RoomManagement knows. They are for display only, so without an answer the list shows the
    /// rooms without names.
    /// </summary>
    public static async Task<Either<Exception, ReservationPage>> ToPageAsync(
        this IQueryDispatcher queries, IReadOnlyList<VersionedReservation> reservations, int total, CancellationToken cancellationToken)
    {
        var names = await queries.RoomNamesAsync(reservations.Select(r => r.Reservation.RoomId.Value).Distinct().ToList(), cancellationToken);
        return new ReservationPage(reservations.Select(item => ToDto(item, names)).ToList(), total);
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

    private static ReservationDto ToDto(VersionedReservation item, IReadOnlyDictionary<Guid, string> names)
    {
        var reservation = item.Reservation;
        return new(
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
            item.Version.ToString());
    }
}
