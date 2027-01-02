using System.Text.Json.Serialization;
using LanguageExt;
using Microsoft.EntityFrameworkCore;
using NEvo.Audit;
using NEvo.Authorization;
using NEvo.Booking.RoomManagement.Authorization;
using NEvo.Booking.RoomManagement.Contracts;
using NEvo.Booking.RoomManagement.Domain;
using NEvo.Booking.RoomManagement.Persistence;
using NEvo.Core;
using NEvo.EntityFramework;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Commands;
using NEvo.Messaging.Events;
using NEvo.Messaging.Operations;

namespace NEvo.Booking.RoomManagement.UseCases;

/// <summary>The caller chooses the id of the new room.</summary>
[RequirePermission<ManageRooms>]
public sealed record RegisterRoom(
    [property: JsonRequired] Guid RoomId,
    [property: JsonRequired] Guid HotelId,
    [property: JsonRequired] string Name,
    [property: JsonRequired] int Capacity,
    [property: JsonRequired] Guid OperationId) : Command<SavedRoom>, IRepeatableMessage;

[Audited("rooms.register")]
public sealed class RegisterRoomHandler(RoomManagementDbContext db, IEventPublisher events, IAuditLog audit)
    : ICommandHandler<RegisterRoom, SavedRoom>
{
    public async Task<Either<Exception, SavedRoom>> HandleAsync(
        RegisterRoom command, IMessageContext context, CancellationToken cancellationToken)
    {
        if (await db.Rooms.AnyAsync(room => room.Id == command.RoomId, cancellationToken))
        {
            return Refusals.RoomAlreadyRegistered.ToException();
        }

        return await Room.Register(command.RoomId, command.HotelId, command.Name, command.Capacity)
            .MapLeft(RefusalTranslation.ToException)
            .BindAsync(room => SaveAndPublishAsync(room, cancellationToken));
    }

    private async Task<Either<Exception, SavedRoom>> SaveAndPublishAsync(Room room, CancellationToken cancellationToken)
    {
        var added = db.Rooms.Add(room);
        audit.Record(new AuditEvent("room.registered", Target: $"room:{room.Id}"));
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            added.State = EntityState.Detached;
            if (await db.Rooms.AsNoTracking().AnyAsync(x => x.Id == room.Id, cancellationToken))
            {
                return Refusals.RoomAlreadyRegistered.ToException();
            }

            throw;
        }

        return await events.PublishAsync(new RoomRegistered(room.Id, room.HotelId), cancellationToken)
            .MapAsync(_ => new SavedRoom(db.VersionOf(room)));
    }
}
