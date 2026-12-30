using System.Net;
using FluentAssertions;
using NEvo.Audit;

namespace NEvo.Booking.Tests.Scenarios;

/// <summary>The scenarios of Availability. Each setup of the system derives a class and starts the system.</summary>
public abstract class AvailabilityScenarios : IAsyncLifetime
{
    private static readonly Days Stay = new(10, 15);

    private IBookingSystem _system = default!;

    protected abstract Task<IBookingSystem> StartAsync(IReadOnlyList<User> users);

    public async Task InitializeAsync() => _system = await StartAsync(Users.All);

    public async Task DisposeAsync() => await _system.DisposeAsync();

    private HttpClient Planner => _system.Availability(Users.PlannerOfA);

    private async Task ShouldBeFreeAsync(Days days, params Guid[] rooms) =>
        (await Planner.FreeRoomsAsync(days)).Should().BeEquivalentTo(rooms);

    [Fact]
    public async Task FreeRooms_RegisteredRoom_IsFreeForTheStaffOfItsHotel()
    {
        // Arrange
        var roomId = await _system.ARoomAsync();

        // Act & Assert
        foreach (var user in new[] { Users.ManagerOfA, Users.ReceptionOfA, Users.PlannerOfA })
        {
            (await _system.Availability(user).FreeRoomsAsync(Stay)).Should().Equal(roomId);
        }
    }

    [Fact]
    public async Task Maintenance_PlannedThenCancelled_BlocksItsDaysInBetween()
    {
        // Arrange
        var roomId = await _system.ARoomAsync();

        // Act
        var maintenanceId = await Planner.PlannedAsync(roomId, Stay);

        // Assert
        await ShouldBeFreeAsync(new(14, 16));
        await ShouldBeFreeAsync(new(5, 10), roomId);    // periods that only touch
        await ShouldBeFreeAsync(new(15, 20), roomId);
        await (await Planner.PlanAsync(Guid.NewGuid(), roomId, new(14, 16))).ShouldBeRefusedAsync("room.not-available");

        // Act
        await (await Planner.CancelMaintenanceAsync(maintenanceId)).ShouldBeOkAsync();

        // Assert
        await ShouldBeFreeAsync(Stay, roomId);
    }

    [Fact]
    public async Task Maintenance_ChangedThenCompleted_StaysAsItIs()
    {
        // Arrange
        var roomId = await _system.ARoomAsync();
        var maintenanceId = await Planner.PlannedAsync(roomId, Stay);

        // Act
        await (await Planner.ChangeMaintenanceAsync(maintenanceId, new(20, 25))).ShouldBeOkAsync();

        // Assert
        await ShouldBeFreeAsync(Stay, roomId);
        await ShouldBeFreeAsync(new(20, 21));

        // Act
        await (await Planner.CompleteMaintenanceAsync(maintenanceId)).ShouldBeOkAsync();

        // Assert
        await ShouldBeFreeAsync(new(20, 21), roomId);
        await (await Planner.ChangeMaintenanceAsync(maintenanceId, Stay)).ShouldBeRefusedAsync("maintenance.not-planned");
        await (await Planner.CompleteMaintenanceAsync(maintenanceId)).ShouldBeRefusedAsync("maintenance.not-planned");
        await (await Planner.CancelMaintenanceAsync(maintenanceId)).ShouldBeRefusedAsync("maintenance.not-planned");
    }

    [Fact]
    public async Task PlanMaintenance_RepeatedId_ChangesNothing()
    {
        // Arrange
        var roomId = await _system.ARoomAsync();
        var other = await _system.ARoomAsync("102");
        var maintenanceId = await Planner.PlannedAsync(roomId, Stay);

        // Act & Assert
        await (await Planner.PlanAsync(maintenanceId, roomId, Stay)).ShouldBeRefusedAsync("maintenance.already-planned");
        await (await Planner.PlanAsync(maintenanceId, other, Stay)).ShouldBeRefusedAsync("maintenance.already-planned");
        await (await Planner.CancelMaintenanceAsync(maintenanceId)).ShouldBeOkAsync();
        await (await Planner.PlanAsync(maintenanceId, roomId, Stay)).ShouldBeRefusedAsync("maintenance.already-planned");

        await ShouldBeFreeAsync(Stay, roomId, other);
    }

    [Fact]
    public async Task Maintenance_InvalidPeriodOrMissingId_IsRefused()
    {
        // Arrange
        var roomId = await _system.ARoomAsync();

        // Act & Assert
        await (await Planner.PlanAsync(Guid.NewGuid(), roomId, new(10, 10))).ShouldBeRefusedAsync("period.invalid");
        await (await Planner.PlanAsync(Guid.Empty, roomId, Stay)).ShouldBeRefusedAsync("maintenance.missing-id");
        await (await Planner.GetFreeRoomsAsync(new(15, 10))).ShouldBeRefusedAsync("period.invalid");

        await ShouldBeFreeAsync(Stay, roomId);
    }

    [Fact]
    public async Task Maintenance_DeactivatedRoom_TakesNoNewOneAndKeepsItsOwn()
    {
        // Arrange
        var roomId = await _system.ARoomAsync();
        var maintenanceId = await Planner.PlannedAsync(roomId, Stay);

        // Act
        await (await _system.RoomManagement(Users.ManagerOfA).DeactivateAsync(roomId)).ShouldBeOkAsync();

        // Assert
        await Eventually.HoldsAsync(() => ShouldBeFreeAsync(new(20, 25)));
        await (await Planner.PlanAsync(Guid.NewGuid(), roomId, new(20, 25))).ShouldBeRefusedAsync("room.not-available");
        await (await Planner.ChangeMaintenanceAsync(maintenanceId, new(11, 16))).ShouldBeOkAsync();
        await (await Planner.CompleteMaintenanceAsync(maintenanceId)).ShouldBeOkAsync();
    }

    [Fact]
    public async Task Maintenance_WithoutATokenOrTheRole_IsNotDone()
    {
        // Arrange
        var roomId = await _system.ARoomAsync();
        var maintenanceId = await Planner.PlannedAsync(roomId, Stay);

        // Act & Assert
        var anonymous = _system.Availability(null);
        (await anonymous.GetFreeRoomsAsync(Stay)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await anonymous.PlanAsync(Guid.NewGuid(), roomId, new(20, 25))).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        (await _system.Availability(Users.Nobody).GetFreeRoomsAsync(Stay)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        foreach (var user in new[] { Users.Nobody, Users.ReceptionOfA })
        {
            var client = _system.Availability(user);
            foreach (var response in new[]
                     {
                         await client.PlanAsync(Guid.NewGuid(), roomId, new(20, 25)),
                         await client.ChangeMaintenanceAsync(maintenanceId, new(20, 25)),
                         await client.CompleteMaintenanceAsync(maintenanceId),
                         await client.CancelMaintenanceAsync(maintenanceId)
                     })
            {
                response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
            }
        }

        await ShouldBeFreeAsync(new(20, 25), roomId);
        await ShouldBeFreeAsync(Stay);
    }

    [Fact]
    public async Task Availability_RoleInOneHotel_GivesNothingInAnother()
    {
        // Arrange
        var roomId = await _system.ARoomAsync();
        var roomOfB = await _system.ARoomAsync("201", Hotels.B);
        var maintenanceId = await Planner.PlannedAsync(roomId, Stay);
        var managerOfB = _system.Availability(Users.ManagerOfB);

        // Act & Assert
        foreach (var response in new[]
                 {
                     await managerOfB.PlanAsync(Guid.NewGuid(), roomId, new(20, 25)),
                     await managerOfB.ChangeMaintenanceAsync(maintenanceId, new(20, 25)),
                     await managerOfB.CompleteMaintenanceAsync(maintenanceId),
                     await managerOfB.CancelMaintenanceAsync(maintenanceId)
                 })
        {
            response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        }

        (await managerOfB.FreeRoomsAsync(new(20, 25))).Should().Equal(roomOfB);
        (await managerOfB.FreeRoomsAsync(new(20, 25), Hotels.A)).Should().BeEmpty();
        await ShouldBeFreeAsync(Stay);
    }

    [Fact]
    public async Task Maintenance_EveryChange_IsAuditedWithWhoMadeIt()
    {
        // Arrange
        var roomId = await _system.ARoomAsync();
        var first = await Planner.PlannedAsync(roomId, Stay);

        // Act
        await (await Planner.ChangeMaintenanceAsync(first, new(11, 15))).ShouldBeOkAsync();
        await (await Planner.CompleteMaintenanceAsync(first)).ShouldBeOkAsync();
        var second = await Planner.PlannedAsync(roomId, Stay);
        await (await Planner.CancelMaintenanceAsync(second)).ShouldBeOkAsync();
        await (await Planner.CancelMaintenanceAsync(second)).ShouldBeRefusedAsync("maintenance.not-planned");
        (await _system.Availability(Users.ReceptionOfA).CancelMaintenanceAsync(second)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Assert
        await Eventually.HoldsAsync(async () =>
        {
            var records = (await _system.AvailabilityAuditAsync()).Where(r => r.Operation.StartsWith("maintenance.")).ToList();
            var planner = Users.PlannerOfA.Name;
            records.Where(r => r.Outcome == AuditOutcome.Succeeded).Select(r => (r.Operation, r.Action, r.Target, r.ActorId))
                .Should().BeEquivalentTo(
                [
                    ("maintenance.plan", "maintenance.planned", (string?)$"maintenance:{first}", (string?)planner),
                    ("maintenance.change", "maintenance.changed", $"maintenance:{first}", planner),
                    ("maintenance.complete", "maintenance.completed", $"maintenance:{first}", planner),
                    ("maintenance.plan", "maintenance.planned", $"maintenance:{second}", planner),
                    ("maintenance.cancel", "maintenance.cancelled", $"maintenance:{second}", planner)
                ]);
            records.Where(r => r.Outcome == AuditOutcome.Failed).Select(r => (r.Operation, r.ActorId))
                .Should().Equal(("maintenance.cancel", planner));
            records.Where(r => r.Outcome == AuditOutcome.Denied).Select(r => (r.Operation, r.ActorId))
                .Should().Equal(("maintenance.cancel", Users.ReceptionOfA.Name));
        });
    }
}
