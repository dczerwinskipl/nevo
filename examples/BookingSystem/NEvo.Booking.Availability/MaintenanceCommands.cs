using LanguageExt;
using Microsoft.EntityFrameworkCore;
using NEvo.Audit;
using NEvo.Authorization;
using NEvo.Booking.Availability.Domain;
using NEvo.Core;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Commands;
using NEvo.Messaging.Ddd;

namespace NEvo.Booking.Availability;

// The days are whole, and the last one is free.

/// <summary>The caller chooses the id of the maintenance.</summary>
[RequirePermission<ManageMaintenance>]
public sealed record PlanMaintenance(Guid MaintenanceId, Guid RoomId, DateOnly Start, DateOnly End) : Command;

[RequirePermission<ManageMaintenance>]
public sealed record ChangeMaintenance(Guid MaintenanceId, DateOnly Start, DateOnly End) : Command;

[RequirePermission<ManageMaintenance>]
public sealed record CompleteMaintenance(Guid MaintenanceId) : Command;

[RequirePermission<ManageMaintenance>]
public sealed record CancelMaintenance(Guid MaintenanceId) : Command;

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

[Audited("maintenance.change")]
public sealed class ChangeMaintenanceHandler(
    IAuthorizer authorizer, AvailabilityDbContext db, IDomainEventDispatcher domainEvents, TimeProvider clock)
    : ICommandHandler<ChangeMaintenance>
{
    public Task<Either<Exception, Unit>> HandleAsync(ChangeMaintenance command, IMessageContext context, CancellationToken cancellationToken)
    {
        var maintenanceId = new MaintenanceId(command.MaintenanceId);
        return authorizer.LoadForMaintenanceAsync(db, maintenanceId, cancellationToken)
            .BindAsync(room => Period.Create(command.Start, command.End)
                .Bind(period => room.ChangeMaintenance(maintenanceId, period, clock.GetUtcNow()))
                .MapLeft(RefusalExtensions.ToException)
                .BindAsync(_ => db.SaveRoomAsync(cancellationToken))
                .BindAsync(_ => domainEvents.DispatchAsync(room, cancellationToken)));
    }
}

[Audited("maintenance.complete")]
public sealed class CompleteMaintenanceHandler(IAuthorizer authorizer, AvailabilityDbContext db, IDomainEventDispatcher domainEvents)
    : ICommandHandler<CompleteMaintenance>
{
    public Task<Either<Exception, Unit>> HandleAsync(CompleteMaintenance command, IMessageContext context, CancellationToken cancellationToken)
    {
        var maintenanceId = new MaintenanceId(command.MaintenanceId);
        return authorizer.LoadForMaintenanceAsync(db, maintenanceId, cancellationToken)
            .BindAsync(room => room.CompleteMaintenance(maintenanceId)
                .MapLeft(RefusalExtensions.ToException)
                .BindAsync(_ => db.SaveRoomAsync(cancellationToken))
                .BindAsync(_ => domainEvents.DispatchAsync(room, cancellationToken)));
    }
}

[Audited("maintenance.cancel")]
public sealed class CancelMaintenanceHandler(IAuthorizer authorizer, AvailabilityDbContext db, IDomainEventDispatcher domainEvents)
    : ICommandHandler<CancelMaintenance>
{
    public Task<Either<Exception, Unit>> HandleAsync(CancelMaintenance command, IMessageContext context, CancellationToken cancellationToken)
    {
        var maintenanceId = new MaintenanceId(command.MaintenanceId);
        return authorizer.LoadForMaintenanceAsync(db, maintenanceId, cancellationToken)
            .BindAsync(room => room.CancelMaintenance(maintenanceId)
                .MapLeft(RefusalExtensions.ToException)
                .BindAsync(_ => db.SaveRoomAsync(cancellationToken))
                .BindAsync(_ => domainEvents.DispatchAsync(room, cancellationToken)));
    }
}

internal static class MaintenanceLookup
{
    /// <summary>The room of a maintenance, when the caller may manage maintenance there.</summary>
    public static Task<Either<Exception, Room>> LoadForMaintenanceAsync(
        this IAuthorizer authorizer, AvailabilityDbContext db, MaintenanceId maintenanceId, CancellationToken cancellationToken) =>
        authorizer.For<ManageMaintenance>().Query(db.RoomsWithClaims)
            .Where(room => room.Maintenances.Any(m => m.Id == maintenanceId))
            .SingleOrNoneAsync(cancellationToken)
            .RequireSome(() => new MaintenanceNotFoundException(maintenanceId.Value));
}
