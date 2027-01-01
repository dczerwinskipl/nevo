using System.Text.Json.Serialization;
using LanguageExt;
using Microsoft.EntityFrameworkCore;
using NEvo.Audit;
using NEvo.Authorization;
using NEvo.Booking.RoomManagement.Authorization;
using NEvo.Booking.RoomManagement.Persistence;
using NEvo.EntityFramework;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Commands;
using NEvo.Messaging.Operations;
using static LanguageExt.Prelude;

namespace NEvo.Booking.RoomManagement.UseCases;

[RequirePermission<ManageRooms>]
public sealed record ChangeRoom(
    [property: JsonRequired] Guid HotelId,
    [property: JsonRequired] Guid RoomId,
    [property: JsonRequired] string Name,
    [property: JsonRequired] int Capacity,
    [property: JsonRequired] Guid Version,
    [property: JsonRequired] Guid OperationId) : Command<SavedRoom>, IRepeatableMessage;

[Audited("rooms.change")]
public sealed class ChangeRoomHandler(RoomManagementDbContext db, IAuditLog audit)
    : ICommandHandler<ChangeRoom, SavedRoom>
{
    public async Task<Either<Exception, SavedRoom>> HandleAsync(
        ChangeRoom command, IMessageContext context, CancellationToken cancellationToken)
    {
        var room = await db.Rooms.SingleOrDefaultAsync(
            x => x.Id == command.RoomId && x.HotelId == command.HotelId, cancellationToken);
        if (room is null)
        {
            return new RoomNotFoundException(command.RoomId);
        }

        return await db.RequireVersion(room, command.Version)
            .Bind(current => current.Change(command.Name, command.Capacity).MapLeft(RefusalTranslation.ToException))
            .BindAsync(async _ =>
            {
                audit.Record(new AuditEvent("room.changed", Target: $"room:{room.Id}"));
                await db.SaveChangesAsync(cancellationToken);
                return Right<Exception, SavedRoom>(new SavedRoom(db.VersionOf(room)));
            });
    }
}
