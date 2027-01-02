using System.Net;
using FluentAssertions;
using LanguageExt;
using Microsoft.Extensions.DependencyInjection;
using NEvo.Audit;
using NEvo.Booking.Availability;
using NEvo.Booking.Availability.Domain;
using NEvo.Booking.Availability.Persistence;
using NEvo.Booking.Tests.Scenarios;
using NEvo.Messaging.Context;
using NEvo.Messaging.Ddd;
using NEvo.Messaging.Handling;
using static LanguageExt.Prelude;
using static NEvo.Booking.Tests.Scenarios.FailureSteps;

namespace NEvo.Booking.Tests.Monolith;

/// <summary>
/// The audit entry of maintenance is written by a domain event handler, after the room was saved. It belongs to the transaction of
/// the command: stored with the change, and gone with it.
/// </summary>
public sealed class MonolithMaintenanceAuditTests
{
    private const string AfterSave = "test.after-save";

    private readonly Switch _switch = new();

    private MonolithSystem Start() => new(Users.All, services: services =>
    {
        services.AddSingleton(_switch);
        services.Configure<MessageHandlerExtractorConfiguration>(extractor => extractor.Handlers.Add(typeof(AuditsAfterTheSave)));
    });

    [Fact]
    public async Task PlanMaintenance_EntryRecordedAfterTheSave_IsStoredWithTheCommit()
    {
        // Arrange
        await using var system = Start();
        var roomId = await system.ARoomAsync();
        var maintenanceId = Guid.NewGuid();

        // Act
        var response = await system.Availability(Users.PlannerOfA).PlanAsync(maintenanceId, roomId, Stay);

        // Assert
        await response.ShouldBeOkAsync();
        _switch.RoomWasSaved.Should().BeTrue();
        (await system.AvailabilityAuditAsync()).Where(r => r.Operation == "maintenance.plan")
            .Select(r => (r.Action, r.Target, r.Outcome))
            .Should().BeEquivalentTo(
            [
                (AfterSave, (string?)$"maintenance:{maintenanceId}", AuditOutcome.Succeeded),
                ("maintenance.planned", $"maintenance:{maintenanceId}", AuditOutcome.Succeeded)
            ]);
    }

    [Fact]
    public async Task PlanMaintenance_FailureAfterTheEntryWasRecorded_RollsBackTheEntryAndTheChange()
    {
        // Arrange
        await using var system = Start();
        var roomId = await system.ARoomAsync();
        _switch.Fail = true;

        // Act
        var response = await system.Availability(Users.PlannerOfA).PlanAsync(Guid.NewGuid(), roomId, Stay);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        _switch.RoomWasSaved.Should().BeTrue();
        (await system.AvailabilityAuditAsync()).Where(r => r.Operation == "maintenance.plan")
            .Should().ContainSingle().Which.Outcome.Should().Be(AuditOutcome.Failed);
        await system.ShouldBeFreeAsync(roomId, Stay);
    }

    private sealed class Switch
    {
        public bool Fail { get; set; }

        public bool RoomWasSaved { get; set; }
    }

    // Runs after the audit trail of the module, which is registered first.
    private sealed class AuditsAfterTheSave(AvailabilityDbContext db, IAuditLog audit, Switch behaviour)
        : IDomainEventHandler<MaintenancePlanned>
    {
        public Task<Either<Exception, Unit>> HandleAsync(
            MaintenancePlanned domainEvent, IMessageContext context, CancellationToken cancellationToken)
        {
            behaviour.RoomWasSaved = !db.ChangeTracker.HasChanges();
            audit.Record(new AuditEvent(AfterSave, Target: $"maintenance:{domainEvent.Maintenance}"));
            return Task.FromResult<Either<Exception, Unit>>(
                behaviour.Fail ? new InvalidOperationException("The test fails after the entry was recorded.") : unit);
        }
    }
}
