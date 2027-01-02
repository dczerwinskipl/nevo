using LanguageExt;
using Microsoft.EntityFrameworkCore;
using NEvo.Audit;
using NEvo.Authorization;
using NEvo.Booking.Availability.Authorization;
using NEvo.Booking.Availability.Domain;
using NEvo.Booking.Availability.Persistence;
using NEvo.Core;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Commands;
using NEvo.Messaging.Ddd;

namespace NEvo.Booking.Availability.UseCases;

// The command names no hotel: the hotel is that of the room. So the handler itself asks for the permission on the rooms
// it reads. The days are whole, and the last one is free.

/// <summary>The caller chooses the id of the maintenance.</summary>
[RequirePermission<ManageMaintenance>]
public sealed record PlanMaintenance(Guid MaintenanceId, Guid RoomId, DateOnly Start, DateOnly End) : Command;

[Audited("maintenance.plan")]
public sealed class PlanMaintenanceHandler(
    IAuthorizer authorizer, AvailabilityDbContext db, IDomainEventDispatcher domainEvents, TimeProvider clock)
    : ICommandHandler<PlanMaintenance>
{
    public Task<Either<Exception, Unit>> HandleAsync(PlanMaintenance command, IMessageContext context, CancellationToken cancellationToken)
    {
        var roomId = new RoomId(command.RoomId);
        return authorizer.For<ManageMaintenance>().Query(db.RoomsWithClaims)
            .Where(room => room.Id == roomId)
            .SingleOrNoneAsync(cancellationToken)
            .RequireSome(() => new RoomNotFoundException(command.RoomId))
            .BindAsync(room => PlanAsync(room, command, cancellationToken));
    }

    private async Task<Either<Exception, Unit>> PlanAsync(Room room, PlanMaintenance command, CancellationToken cancellationToken)
    {
        var maintenanceId = new MaintenanceId(command.MaintenanceId);

        // The domain sees the maintenance of this room only; an id is used once in all of them.
        var isUsedElsewhere = await db.Rooms.AnyAsync(
            other => other.Id != room.Id && other.Maintenances.Any(m => m.Id == maintenanceId), cancellationToken);
        if (isUsedElsewhere)
        {
            return Refusals.MaintenanceAlreadyPlanned.ToException();
        }

        return await Period.Create(command.Start, command.End)
            .Bind(period => room.PlanMaintenance(maintenanceId, period, clock.GetUtcNow()))
            .MapLeft(RefusalExtensions.ToException)
            .BindAsync(_ => db.SaveRoomAsync(cancellationToken))
            .BindAsync(_ => domainEvents.DispatchAsync(room, cancellationToken));
    }
}
