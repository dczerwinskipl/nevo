using LanguageExt;
using Microsoft.EntityFrameworkCore;
using NEvo.Authorization;
using NEvo.Booking.Availability.Domain;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Queries;

namespace NEvo.Booking.Availability;

/// <summary>The rooms that are free on all of these days, the last day excluded.</summary>
[RequirePermission<ReadAvailability>] // no grant at all -> 403; otherwise the rows are filtered
public sealed record GetFreeRooms(DateOnly Start, DateOnly End, Guid? HotelId = null) : Query<FreeRooms>;

public sealed record FreeRoom(Guid RoomId, Guid HotelId);

public sealed record FreeRooms(IReadOnlyList<FreeRoom> Items);

public sealed class GetFreeRoomsHandler(IAuthorizer authorizer, AvailabilityDbContext db, TimeProvider clock)
    : IQueryHandler<GetFreeRooms, FreeRooms>
{
    public Task<Either<Exception, FreeRooms>> HandleAsync(GetFreeRooms query, IMessageContext context, CancellationToken cancellationToken) =>
        Period.Create(query.Start, query.End)
            .MapLeft(RefusalTranslation.ToException)
            .BindAsync(period =>
            {
                var visible = authorizer.For<ReadAvailability>().Query(db.RoomsWithClaims.AsNoTracking());
                if (query.HotelId is { } hotelId)
                {
                    visible = visible.Where(room => room.HotelId == hotelId);
                }

                // What "free" means is a rule of the domain, so it is asked here and not written again as a database query.
                var now = clock.GetUtcNow();
                return visible
                    .Where(room => room.IsActive)
                    .OrderBy(room => room.Id)
                    .ToListAsync(cancellationToken)
                    .MapAsync(rooms => new FreeRooms(
                        rooms.Where(room => room.IsFree(period, now)).Select(room => new FreeRoom(room.Id, room.HotelId)).ToList()));
            });
}
