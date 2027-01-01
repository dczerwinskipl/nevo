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
public sealed record CompleteMaintenance(Guid MaintenanceId) : Command;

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
