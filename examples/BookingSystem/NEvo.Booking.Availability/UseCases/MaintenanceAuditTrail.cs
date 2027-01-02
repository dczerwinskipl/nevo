using LanguageExt;
using NEvo.Audit;
using NEvo.Booking.Availability.Domain;
using NEvo.Core;
using NEvo.Messaging.Context;
using NEvo.Messaging.Ddd;

namespace NEvo.Booking.Availability.UseCases;

/// <summary>Writes every change of maintenance to the audit log, as part of the audited command that made it.</summary>
internal sealed class MaintenanceAuditTrail(IAuditLog audit) :
    IDomainEventHandler<MaintenancePlanned>,
    IDomainEventHandler<MaintenanceChanged>,
    IDomainEventHandler<MaintenanceCompleted>,
    IDomainEventHandler<MaintenanceCancelled>
{
    public Task<Either<Exception, Unit>> HandleAsync(
        MaintenancePlanned domainEvent, IMessageContext context, CancellationToken cancellationToken) =>
        Record("maintenance.planned", domainEvent.Maintenance);

    public Task<Either<Exception, Unit>> HandleAsync(
        MaintenanceChanged domainEvent, IMessageContext context, CancellationToken cancellationToken) =>
        Record("maintenance.changed", domainEvent.Maintenance);

    public Task<Either<Exception, Unit>> HandleAsync(
        MaintenanceCompleted domainEvent, IMessageContext context, CancellationToken cancellationToken) =>
        Record("maintenance.completed", domainEvent.Maintenance);

    public Task<Either<Exception, Unit>> HandleAsync(
        MaintenanceCancelled domainEvent, IMessageContext context, CancellationToken cancellationToken) =>
        Record("maintenance.cancelled", domainEvent.Maintenance);

    private Task<Either<Exception, Unit>> Record(string action, MaintenanceId maintenance)
    {
        audit.Record(new AuditEvent(action, Target: $"maintenance:{maintenance}"));
        return UnitExt.DefaultEitherTask;
    }
}
