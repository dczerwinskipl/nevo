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

[RequirePermission<ManageMaintenance>]
public sealed record ChangeMaintenance(Guid MaintenanceId, DateOnly Start, DateOnly End) : Command;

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
