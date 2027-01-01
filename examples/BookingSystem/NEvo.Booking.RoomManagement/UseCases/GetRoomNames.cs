using LanguageExt;
using Microsoft.EntityFrameworkCore;
using NEvo.Booking.RoomManagement.Contracts;
using NEvo.Booking.RoomManagement.Persistence;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Queries;

namespace NEvo.Booking.RoomManagement.UseCases;

public sealed class GetRoomNamesHandler(RoomManagementDbContext db) : IQueryHandler<GetRoomNames, IReadOnlyList<RoomName>>
{
    public async Task<Either<Exception, IReadOnlyList<RoomName>>> HandleAsync(
        GetRoomNames query, IMessageContext context, CancellationToken cancellationToken)
    {
        var ids = query.RoomIds;
        return await db.Rooms.AsNoTracking()
            .Where(room => ids.Contains(room.Id))
            .Select(room => new RoomName(room.Id, room.Name))
            .ToListAsync(cancellationToken);
    }
}
