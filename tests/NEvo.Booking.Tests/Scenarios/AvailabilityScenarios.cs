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

    /// <summary>A room that Availability has heard of.</summary>
    private async Task<Guid> ARoomAsync(Guid? hotelId = null, string name = "101")
    {
        var hotel = hotelId ?? Hotels.A;
        var manager = hotel == Hotels.A ? Users.ManagerOfA : Users.ManagerOfB;
        var roomId = await _system.RoomManagement(manager).RegisteredAsync(hotel, name);
        await Eventually.HoldsAsync(async () =>
            (await _system.Availability(manager).FreeRoomsAsync(Stay)).Should().Contain(roomId));
        return roomId;
    }

    private async Task ShouldBeFreeAsync(Days days, params Guid[] rooms) =>
        (await Planner.FreeRoomsAsync(days)).Should().BeEquivalentTo(rooms);

    [Fact]
    public async Task ARegisteredRoom_IsFree_ForTheStaffOfItsHotel()
    {
        var roomId = await ARoomAsync();

        foreach (var user in new[] { Users.ManagerOfA, Users.ReceptionOfA, Users.PlannerOfA })
        {
            (await _system.Availability(user).FreeRoomsAsync(Stay)).Should().Equal(roomId);
        }
    }

    [Fact]
    public async Task Maintenance_BlocksItsDays_UntilItIsCancelled()
    {
        var roomId = await ARoomAsync();

        var maintenanceId = await Planner.PlannedAsync(roomId, Stay);

        await ShouldBeFreeAsync(new(14, 16));
        await ShouldBeFreeAsync(new(5, 10), roomId);    // periods that only touch
        await ShouldBeFreeAsync(new(15, 20), roomId);
        await (await Planner.PlanAsync(Guid.NewGuid(), roomId, new(14, 16))).ShouldBeRefusedAsync("room.not-available");

        await (await Planner.CancelMaintenanceAsync(maintenanceId)).ShouldBeOkAsync();
        await ShouldBeFreeAsync(Stay, roomId);
    }

    [Fact]
    public async Task Maintenance_IsChanged_ThenCompleted_AndThenStaysAsItIs()
    {
        var roomId = await ARoomAsync();
        var maintenanceId = await Planner.PlannedAsync(roomId, Stay);

        await (await Planner.ChangeMaintenanceAsync(maintenanceId, new(20, 25))).ShouldBeOkAsync();
        await ShouldBeFreeAsync(Stay, roomId);
        await ShouldBeFreeAsync(new(20, 21));

        await (await Planner.CompleteMaintenanceAsync(maintenanceId)).ShouldBeOkAsync();
        await ShouldBeFreeAsync(new(20, 21), roomId);
        await (await Planner.ChangeMaintenanceAsync(maintenanceId, Stay)).ShouldBeRefusedAsync("maintenance.not-planned");
        await (await Planner.CompleteMaintenanceAsync(maintenanceId)).ShouldBeRefusedAsync("maintenance.not-planned");
        await (await Planner.CancelMaintenanceAsync(maintenanceId)).ShouldBeRefusedAsync("maintenance.not-planned");
    }

    [Fact]
    public async Task APlan_ThatIsRepeated_ChangesNothing()
    {
        var roomId = await ARoomAsync();
        var other = await ARoomAsync(name: "102");
        var maintenanceId = await Planner.PlannedAsync(roomId, Stay);

        await (await Planner.PlanAsync(maintenanceId, roomId, Stay)).ShouldBeRefusedAsync("maintenance.already-planned");
        await (await Planner.PlanAsync(maintenanceId, other, Stay)).ShouldBeRefusedAsync("maintenance.already-planned");
        await (await Planner.CancelMaintenanceAsync(maintenanceId)).ShouldBeOkAsync();
        await (await Planner.PlanAsync(maintenanceId, roomId, Stay)).ShouldBeRefusedAsync("maintenance.already-planned");

        await ShouldBeFreeAsync(Stay, roomId, other);
    }

    [Fact]
    public async Task AnInvalidPeriodOrAMissingId_IsRefused()
    {
        var roomId = await ARoomAsync();

        await (await Planner.PlanAsync(Guid.NewGuid(), roomId, new(10, 10))).ShouldBeRefusedAsync("period.invalid");
        await (await Planner.PlanAsync(Guid.Empty, roomId, Stay)).ShouldBeRefusedAsync("maintenance.missing-id");
        await (await Planner.GetFreeRoomsAsync(new(15, 10))).ShouldBeRefusedAsync("period.invalid");

        await ShouldBeFreeAsync(Stay, roomId);
    }

    [Fact]
    public async Task ADeactivatedRoom_IsNotFree_AndTakesNoMaintenance_ButKeepsItsOwn()
    {
        var roomId = await ARoomAsync();
        var maintenanceId = await Planner.PlannedAsync(roomId, Stay);

        await (await _system.RoomManagement(Users.ManagerOfA).DeactivateAsync(roomId)).ShouldBeOkAsync();

        await Eventually.HoldsAsync(() => ShouldBeFreeAsync(new(20, 25)));
        await (await Planner.PlanAsync(Guid.NewGuid(), roomId, new(20, 25))).ShouldBeRefusedAsync("room.not-available");
        await (await Planner.ChangeMaintenanceAsync(maintenanceId, new(11, 16))).ShouldBeOkAsync();
        await (await Planner.CompleteMaintenanceAsync(maintenanceId)).ShouldBeOkAsync();
    }

    [Fact]
    public async Task WithoutAToken_OrWithoutTheRole_NothingIsDone()
    {
        var roomId = await ARoomAsync();
        var maintenanceId = await Planner.PlannedAsync(roomId, Stay);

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
    public async Task ARoleInOneHotel_GivesNothingInAnother()
    {
        var roomId = await ARoomAsync();
        var roomOfB = await ARoomAsync(Hotels.B, "201");
        var maintenanceId = await Planner.PlannedAsync(roomId, Stay);
        var managerOfB = _system.Availability(Users.ManagerOfB);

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
    public async Task EveryChangeOfMaintenance_IsAudited_WithWhoMadeIt()
    {
        var roomId = await ARoomAsync();
        var first = await Planner.PlannedAsync(roomId, Stay);
        await (await Planner.ChangeMaintenanceAsync(first, new(11, 15))).ShouldBeOkAsync();
        await (await Planner.CompleteMaintenanceAsync(first)).ShouldBeOkAsync();
        var second = await Planner.PlannedAsync(roomId, Stay);
        await (await Planner.CancelMaintenanceAsync(second)).ShouldBeOkAsync();
        await (await Planner.CancelMaintenanceAsync(second)).ShouldBeRefusedAsync("maintenance.not-planned");
        (await _system.Availability(Users.ReceptionOfA).CancelMaintenanceAsync(second)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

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
