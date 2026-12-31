using LanguageExt;
using Microsoft.EntityFrameworkCore;
using NEvo.Authorization;
using NEvo.Booking.RoomManagement.Contracts;
using NEvo.Booking.RoomManagement.Domain;
using NEvo.Core;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Queries;
using static LanguageExt.Prelude;

namespace NEvo.Booking.RoomManagement;

[RequirePermission<ReadRooms>] // no grant at all -> 403; otherwise the rows are filtered
public sealed record GetRooms(Guid? HotelId = null, int Skip = 0, int Take = 20) : Query<RoomPage>;

public sealed record RoomDto(Guid RoomId, Guid HotelId, string Name, int Capacity, string Status, string Version);

public sealed record RoomPage(IReadOnlyList<RoomDto> Items, int Total);

public sealed class GetRoomsHandler(IAuthorizer authorizer, RoomManagementDbContext db) : IQueryHandler<GetRooms, RoomPage>
{
    private const int MaxTake = 100;

    public Task<Either<Exception, RoomPage>> HandleAsync(GetRooms query, IMessageContext context, CancellationToken cancellationToken)
    {
        var visible = authorizer.For<ReadRooms>().Query(db.Rooms);
        if (query.HotelId is { } hotelId)
        {
            visible = visible.Where(room => room.HotelId == hotelId);
        }

        return visible
            .OrderBy(room => room.Name)
            .ThenBy(room => room.Id)
            .Skip(Math.Max(query.Skip, 0))
            .Take(Math.Clamp(query.Take, 0, MaxTake))
            .Select(room => new { room.Id, room.HotelId, room.Name, room.Capacity, room.Status, room.Version })
            .ToListAsync(cancellationToken)
            .BindAsync(rooms => visible.CountAsync(cancellationToken) // the total counts the same permitted rows
                .MapAsync(total => new RoomPage(
                    rooms.Select(room => new RoomDto(
                        room.Id, room.HotelId, room.Name, room.Capacity,
                        room.Status == RoomStatus.Active ? "Active" : "Inactive",
                        room.Version.ToString("N"))).ToList(),
                    total)));
    }
}

public sealed class GetRoomNamesHandler(RoomManagementDbContext db) : IQueryHandler<GetRoomNames, IReadOnlyList<RoomName>>
{
    public async Task<Either<Exception, IReadOnlyList<RoomName>>> HandleAsync(GetRoomNames query, IMessageContext context, CancellationToken cancellationToken)
    {
        var ids = query.RoomIds;
        return await db.Rooms.AsNoTracking()
            .Where(room => ids.Contains(room.Id))
            .Select(room => new RoomName(room.Id, room.Name))
            .ToListAsync(cancellationToken);
    }
}
