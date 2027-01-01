using FluentAssertions;
using LanguageExt;
using NEvo.Audit;
using NEvo.Booking.Availability;
using NEvo.Booking.Availability.Domain;
using NEvo.Booking.Availability.UseCases;
using NEvo.Messaging.Context;

namespace NEvo.Booking.Tests.Domain;

public class MaintenanceAuditTrailTests
{
    private readonly RecordingAuditLog _log = new();
    private readonly RoomId _room = new(Guid.NewGuid());
    private readonly Guid _maintenance = Guid.NewGuid();

    [Fact]
    public async Task HandleAsync_ForEveryMaintenanceEvent_RecordsItsActionOnTheMaintenance()
    {
        // Arrange
        var trail = new MaintenanceAuditTrail(_log);
        var id = new MaintenanceId(_maintenance);
        var context = default(IMessageContext)!;

        // Act
        await trail.HandleAsync(new MaintenancePlanned(_room, id), context, CancellationToken.None);
        await trail.HandleAsync(new MaintenanceChanged(_room, id), context, CancellationToken.None);
        await trail.HandleAsync(new MaintenanceCompleted(_room, id), context, CancellationToken.None);
        await trail.HandleAsync(new MaintenanceCancelled(_room, id), context, CancellationToken.None);

        // Assert
        var target = $"maintenance:{_maintenance}";
        _log.Events.Select(e => (e.Action, e.Target)).Should().Equal(
            ("maintenance.planned", target),
            ("maintenance.changed", target),
            ("maintenance.completed", target),
            ("maintenance.cancelled", target));
    }

    private sealed class RecordingAuditLog : IAuditLog
    {
        public List<AuditEvent> Events { get; } = [];

        public Option<AuditOperationInfo> Current => Option<AuditOperationInfo>.None;

        public void Record(AuditEvent auditEvent) => Events.Add(auditEvent);
    }
}
