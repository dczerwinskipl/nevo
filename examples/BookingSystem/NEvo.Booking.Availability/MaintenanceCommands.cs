using LanguageExt;
using Microsoft.EntityFrameworkCore;
using NEvo.Audit;
using NEvo.Authorization;
using NEvo.Booking.Availability.Domain;
using NEvo.Core;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Commands;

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
public sealed class PlanMaintenanceHandler(IAuthorizer authorizer, AvailabilityDbContext db, IAuditLog audit, TimeProvider clock)
    : ICommandHandler<PlanMaintenance>
{
    public Task<Either<Exception, Unit>> HandleAsync(PlanMaintenance command, IMessageContext context, CancellationToken cancellationToken) =>
        authorizer.For<ManageMaintenance>().Query(db.RoomsWithClaims)
            .Where(room => room.Id == command.RoomId)
            .SingleOrNoneAsync(cancellationToken)
            .RequireSome(() => new RoomNotFoundException(command.RoomId))
            .BindAsync(async room =>
            {
                // The domain sees the maintenance of this room only; an id is used once in all of them.
                if (await db.Rooms.AnyAsync(
                        other => other.Id != room.Id && other.Maintenances.Any(m => m.Id == command.MaintenanceId), cancellationToken))
                {
                    return Refusals.MaintenanceAlreadyPlanned.ToException();
                }

                return await Period.Create(command.Start, command.End)
                    .Bind(period => room.PlanMaintenance(command.MaintenanceId, period, clock.GetUtcNow()))
                    .MapLeft(RefusalTranslation.ToException)
                    .BindAsync(_ =>
                    {
                        audit.Record(new AuditEvent("maintenance.planned", Target: $"maintenance:{command.MaintenanceId}"));
                        return db.SaveRoomAsync(cancellationToken);
                    });
            });
}

[Audited("maintenance.change")]
public sealed class ChangeMaintenanceHandler(IAuthorizer authorizer, AvailabilityDbContext db, IAuditLog audit, TimeProvider clock)
    : ICommandHandler<ChangeMaintenance>
{
    public Task<Either<Exception, Unit>> HandleAsync(ChangeMaintenance command, IMessageContext context, CancellationToken cancellationToken) =>
        authorizer.LoadForMaintenanceAsync(db, command.MaintenanceId, cancellationToken)
            .BindAsync(room => Period.Create(command.Start, command.End)
                .Bind(period => room.ChangeMaintenance(command.MaintenanceId, period, clock.GetUtcNow()))
                .MapLeft(RefusalTranslation.ToException)
                .BindAsync(_ =>
                {
                    audit.Record(new AuditEvent("maintenance.changed", Target: $"maintenance:{command.MaintenanceId}"));
                    return db.SaveRoomAsync(cancellationToken);
                }));
}

[Audited("maintenance.complete")]
public sealed class CompleteMaintenanceHandler(IAuthorizer authorizer, AvailabilityDbContext db, IAuditLog audit)
    : ICommandHandler<CompleteMaintenance>
{
    public Task<Either<Exception, Unit>> HandleAsync(CompleteMaintenance command, IMessageContext context, CancellationToken cancellationToken) =>
        authorizer.LoadForMaintenanceAsync(db, command.MaintenanceId, cancellationToken)
            .BindAsync(room => room.CompleteMaintenance(command.MaintenanceId)
                .MapLeft(RefusalTranslation.ToException)
                .BindAsync(_ =>
                {
                    audit.Record(new AuditEvent("maintenance.completed", Target: $"maintenance:{command.MaintenanceId}"));
                    return db.SaveRoomAsync(cancellationToken);
                }));
}

[Audited("maintenance.cancel")]
public sealed class CancelMaintenanceHandler(IAuthorizer authorizer, AvailabilityDbContext db, IAuditLog audit)
    : ICommandHandler<CancelMaintenance>
{
    public Task<Either<Exception, Unit>> HandleAsync(CancelMaintenance command, IMessageContext context, CancellationToken cancellationToken) =>
        authorizer.LoadForMaintenanceAsync(db, command.MaintenanceId, cancellationToken)
            .BindAsync(room => room.CancelMaintenance(command.MaintenanceId)
                .MapLeft(RefusalTranslation.ToException)
                .BindAsync(_ =>
                {
                    audit.Record(new AuditEvent("maintenance.cancelled", Target: $"maintenance:{command.MaintenanceId}"));
                    return db.SaveRoomAsync(cancellationToken);
                }));
}

internal static class MaintenanceLookup
{
    /// <summary>The room of a maintenance, when the caller may manage maintenance there.</summary>
    public static Task<Either<Exception, Room>> LoadForMaintenanceAsync(
        this IAuthorizer authorizer, AvailabilityDbContext db, Guid maintenanceId, CancellationToken cancellationToken) =>
        authorizer.For<ManageMaintenance>().Query(db.RoomsWithClaims)
            .Where(room => room.Maintenances.Any(m => m.Id == maintenanceId))
            .SingleOrNoneAsync(cancellationToken)
            .RequireSome(() => new MaintenanceNotFoundException(maintenanceId));
}
