using LanguageExt;
using Microsoft.EntityFrameworkCore;
using NEvo.Audit;
using NEvo.Authorization;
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
public sealed record RegisterRoom(Guid RoomId, Guid HotelId, string Name, int Capacity) : Command;

[RequirePermission<ManageRooms>]
public sealed record ChangeRoom(Guid RoomId, string Name, int Capacity) : Command;

[RequirePermission<ManageRooms>]
public sealed record DeactivateRoom(Guid RoomId) : Command;

// Every handler saves before it publishes: a refusal or a lost race is found before anything happens in another module.

[Audited("rooms.register")]
public sealed class RegisterRoomHandler(RoomManagementDbContext db, IEventPublisher events, IAuditLog audit) : ICommandHandler<RegisterRoom>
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
                return await events.PublishAsync(new RoomRegistered(room.Id, room.HotelId), cancellationToken);
            });
    }
}

[Audited("rooms.change")]
public sealed class ChangeRoomHandler(IAuthorizer authorizer, RoomManagementDbContext db, IAuditLog audit) : ICommandHandler<ChangeRoom>
{
    public Task<Either<Exception, Unit>> HandleAsync(ChangeRoom command, IMessageContext context, CancellationToken cancellationToken) =>
        authorizer.LoadForChangeAsync(db, command.RoomId, cancellationToken)
            .BindAsync(room => room.Change(command.Name, command.Capacity)
                .MapLeft(RefusalTranslation.ToException)
                .BindAsync(_ =>
                {
                    audit.Record(new AuditEvent("room.changed", Target: $"room:{room.Id}"));
                    return db.SaveRoomAsync(cancellationToken);
                }));
}

[Audited("rooms.deactivate")]
public sealed class DeactivateRoomHandler(IAuthorizer authorizer, RoomManagementDbContext db, IEventPublisher events, IAuditLog audit)
    : ICommandHandler<DeactivateRoom>
{
    public Task<Either<Exception, Unit>> HandleAsync(DeactivateRoom command, IMessageContext context, CancellationToken cancellationToken) =>
        authorizer.LoadForChangeAsync(db, command.RoomId, cancellationToken)
            .BindAsync(room => room.Deactivate()
                .MapLeft(RefusalTranslation.ToException)
                .BindAsync(_ =>
                {
                    audit.Record(new AuditEvent("room.deactivated", Target: $"room:{room.Id}"));
                    return db.SaveRoomAsync(cancellationToken);
                })
                .BindAsync(_ => events.PublishChangeAsync(new RoomDeactivated(room.Id, room.HotelId), cancellationToken)));
}

internal static class RoomPersistence
{
    public static Task<Either<Exception, Room>> LoadForChangeAsync(
        this IAuthorizer authorizer, RoomManagementDbContext db, Guid roomId, CancellationToken cancellationToken) =>
        authorizer.For<ManageRooms>().Query(db.Rooms)
            .Where(room => room.Id == roomId)
            .SingleOrNoneAsync(cancellationToken)
            .RequireSome(() => new RoomNotFoundException(roomId));

    /// <summary>A change of a room that was changed meanwhile stores nothing and is a refusal: the user looks again and repeats.</summary>
    public static async Task<Either<Exception, Unit>> SaveRoomAsync(this RoomManagementDbContext db, CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return unit;
        }
        catch (DbUpdateConcurrencyException)
        {
            return Refusals.RoomChangedMeanwhile.ToException();
        }
    }

    /// <summary>
    /// Publishes what happened to a room. A handler in the same host runs inside the operation; when it loses a race, the
    /// operation is refused as for a lost race of its own. Every other error stays as it is.
    /// </summary>
    public static async Task<Either<Exception, Unit>> PublishChangeAsync(
        this IEventPublisher events, Event change, CancellationToken cancellationToken) =>
        (await events.PublishAsync(change, cancellationToken)).MapLeft(error =>
            error is AggregateException failures && failures.InnerExceptions.All(failure => failure is DbUpdateConcurrencyException)
                ? Refusals.RoomChangedMeanwhile.ToException()
                : error);
}
