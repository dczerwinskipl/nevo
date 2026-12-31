using LanguageExt;
using Microsoft.EntityFrameworkCore;
using NEvo.Audit;
using NEvo.Authorization;
using NEvo.Booking.Operations;
using NEvo.Booking.RoomManagement.Contracts;
using NEvo.Booking.RoomManagement.Domain;
using NEvo.Core;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Commands;
using NEvo.Messaging.Events;
using static LanguageExt.Prelude;

namespace NEvo.Booking.RoomManagement;

/// <summary>The caller chooses the id of the new room.</summary>
[RequirePermission<ManageRooms>]
public sealed record RegisterRoom(Guid RoomId, Guid HotelId, string Name, int Capacity, Guid OperationId) : Command, IUserOperation;

[RequirePermission<ManageRooms>]
public sealed record ChangeRoom(Guid RoomId, string Name, int Capacity, Guid OperationId, string Version) : Command, IVersionedOperation;

[RequirePermission<ManageRooms>]
public sealed record DeactivateRoom(Guid RoomId, Guid OperationId, string Version) : Command, IVersionedOperation;

// Every handler saves before it publishes: a refusal or a lost race is found before anything happens in another module.

[Audited("rooms.register")]
public sealed class RegisterRoomHandler(RoomManagementDbContext db, IEventPublisher events, IAuditLog audit, CurrentOperation operation)
    : ICommandHandler<RegisterRoom>
{
    public async Task<Either<Exception, Unit>> HandleAsync(RegisterRoom command, IMessageContext context, CancellationToken cancellationToken)
    {
        if (await db.Rooms.AnyAsync(room => room.Id == command.RoomId, cancellationToken))
        {
            return Refusals.RoomAlreadyRegistered.ToException();
        }

        return await Room.Register(command.RoomId, command.HotelId, command.Name, command.Capacity)
            .MapLeft(RefusalTranslation.ToException)
            .BindAsync(async room =>
            {
                db.Rooms.Add(room);
                audit.Record(new AuditEvent("room.registered", Target: $"room:{room.Id}"));
                await db.SaveChangesAsync(cancellationToken);
                operation.Made(room.Version);
                return await events.PublishAsync(new RoomRegistered(room.Id, room.HotelId), cancellationToken);
            });
    }
}

[Audited("rooms.change")]
public sealed class ChangeRoomHandler(IAuthorizer authorizer, RoomManagementDbContext db, IAuditLog audit, CurrentOperation operation)
    : ICommandHandler<ChangeRoom>
{
    public Task<Either<Exception, Unit>> HandleAsync(ChangeRoom command, IMessageContext context, CancellationToken cancellationToken) =>
        authorizer.LoadForChangeAsync(db, command.RoomId, command.Version, cancellationToken)
            .BindAsync(room => room.Change(command.Name, command.Capacity)
                .MapLeft(RefusalTranslation.ToException)
                .BindAsync(_ =>
                {
                    audit.Record(new AuditEvent("room.changed", Target: $"room:{room.Id}"));
                    return db.SaveRoomAsync(room, operation, cancellationToken);
                }));
}

[Audited("rooms.deactivate")]
public sealed class DeactivateRoomHandler(IAuthorizer authorizer, RoomManagementDbContext db, IEventPublisher events, IAuditLog audit, CurrentOperation operation)
    : ICommandHandler<DeactivateRoom>
{
    public Task<Either<Exception, Unit>> HandleAsync(DeactivateRoom command, IMessageContext context, CancellationToken cancellationToken) =>
        authorizer.LoadForChangeAsync(db, command.RoomId, command.Version, cancellationToken)
            .BindAsync(room => room.Deactivate()
                .MapLeft(RefusalTranslation.ToException)
                .BindAsync(_ =>
                {
                    audit.Record(new AuditEvent("room.deactivated", Target: $"room:{room.Id}"));
                    return db.SaveRoomAsync(room, operation, cancellationToken);
                })
                .BindAsync(_ => events.PublishAsync(new RoomDeactivated(room.Id, room.HotelId), cancellationToken)));
}

internal static class RoomPersistence
{
    public static Task<Either<Exception, Room>> LoadForChangeAsync(
        this IAuthorizer authorizer, RoomManagementDbContext db, Guid roomId, string version, CancellationToken cancellationToken) =>
        authorizer.For<ManageRooms>().Query(db.Rooms)
            .Where(room => room.Id == roomId)
            .SingleOrNoneAsync(cancellationToken)
            .RequireSome(() => new RoomNotFoundException(roomId))
            .BindAsync(room => room.Version.ToString("N") == version
                ? Right<Exception, Room>(room)
                : Left<Exception, Room>(Conflict()));

    /// <summary>
    /// A change of a room that was changed meanwhile stores nothing. NEvo answers the conflict with 409 and its general code: the
    /// user looks again and repeats.
    /// </summary>
    public static async Task<Either<Exception, Unit>> SaveRoomAsync(
        this RoomManagementDbContext db, Room room, CurrentOperation operation, CancellationToken cancellationToken)
    {
        // Even a no-op must test the original token in the UPDATE.
        db.Entry(room).Property(x => x.Version).IsModified = true;
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            operation.Made(room.Version);
            return unit;
        }
        catch (DbUpdateConcurrencyException)
        {
            return Conflict();
        }
    }

    private static MessageRefusedException Conflict() => new("concurrency-conflict", "The room changed.");
}
