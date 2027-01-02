using System.Text.Json.Serialization;
using LanguageExt;
using Microsoft.EntityFrameworkCore;
using NEvo.Audit;
using NEvo.Authorization;
using NEvo.Booking.RoomManagement.Authorization;
using NEvo.Booking.RoomManagement.Contracts;
using NEvo.Booking.RoomManagement.Persistence;
using NEvo.Core;
using NEvo.EntityFramework;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Commands;
using NEvo.Messaging.Events;
using NEvo.Messaging.Operations;

namespace NEvo.Booking.RoomManagement.UseCases;

[RequirePermission<ManageRooms>]
public sealed record DeactivateRoom(
    [property: JsonRequired] Guid HotelId,
    [property: JsonRequired] Guid RoomId,
    [property: JsonRequired] Guid Version,
    [property: JsonRequired] Guid OperationId) : Command<SavedRoom>, IRepeatableMessage;

[Audited("rooms.deactivate")]
public sealed class DeactivateRoomHandler(RoomManagementDbContext db, IEventPublisher events, IAuditLog audit)
    : ICommandHandler<DeactivateRoom, SavedRoom>
{
    public async Task<Either<Exception, SavedRoom>> HandleAsync(
        DeactivateRoom command, IMessageContext context, CancellationToken cancellationToken)
    {
        var room = await db.Rooms.SingleOrDefaultAsync(
            x => x.Id == command.RoomId && x.HotelId == command.HotelId, cancellationToken);
        if (room is null)
        {
            return new RoomNotFoundException(command.RoomId);
        }

        return await db.RequireVersion(room, command.Version)
            .Bind(current => current.Deactivate().MapLeft(RefusalTranslation.ToException))
            .BindAsync(async _ =>
            {
                audit.Record(new AuditEvent("room.deactivated", Target: $"room:{room.Id}"));
                await db.SaveChangesAsync(cancellationToken);
                return await events.PublishAsync(new RoomDeactivated(room.Id, room.HotelId), cancellationToken)
                    .MapAsync(_ => new SavedRoom(db.VersionOf(room)));
            });
    }
}
