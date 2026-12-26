using System.Net;
using FluentAssertions;
using NEvo.Audit;
using NEvo.Audit.EntityFramework;

namespace NEvo.Booking.Tests.Scenarios;

/// <summary>The scenarios of RoomManagement. Each setup of the system derives a class and starts the system.</summary>
public abstract class RoomScenarios : IAsyncLifetime
{
    private IBookingSystem _system = default!;

    protected abstract Task<IBookingSystem> StartAsync(IReadOnlyList<User> users);

    public async Task InitializeAsync() => _system = await StartAsync(Users.All);

    public async Task DisposeAsync() => await _system.DisposeAsync();

    private HttpClient ManagerOfA => _system.RoomManagement(Users.ManagerOfA);

    private HttpClient ManagerOfB => _system.RoomManagement(Users.ManagerOfB);

    [Fact]
    public async Task ARegisteredRoom_IsListed_ForTheStaffOfItsHotel()
    {
        var roomId = await ManagerOfA.RegisteredAsync(Hotels.A, "101");

        var expected = new RoomView(roomId, Hotels.A, "101", 2, "Active");
        foreach (var user in new[] { Users.ManagerOfA, Users.ReceptionOfA, Users.PlannerOfA })
        {
            (await _system.RoomManagement(user).RoomsAsync()).Items.Should().Equal(expected);
        }
    }

    [Fact]
    public async Task ARoom_IsChanged_ThenDeactivated_AndThenStaysAsItIs()
    {
        var roomId = await ManagerOfA.RegisteredAsync(Hotels.A, "101");

        await (await ManagerOfA.ChangeAsync(roomId, "Suite", 4)).ShouldBeOkAsync();
        await (await ManagerOfA.DeactivateAsync(roomId)).ShouldBeOkAsync();

        await (await ManagerOfA.ChangeAsync(roomId, "Other", 1)).ShouldBeRefusedAsync("room.inactive");
        await (await ManagerOfA.DeactivateAsync(roomId)).ShouldBeRefusedAsync("room.inactive");
        (await ManagerOfA.RoomsAsync()).Items.Should().Equal(new RoomView(roomId, Hotels.A, "Suite", 4, "Inactive"));
    }

    [Theory]
    [InlineData("", 2, "room.invalid-name")]
    [InlineData("101", 0, "room.invalid-capacity")]
    public async Task ARoomWithoutNameOrCapacity_IsRefused_AndNothingIsStored(string name, int capacity, string code)
    {
        await (await ManagerOfA.RegisterAsync(Guid.NewGuid(), Hotels.A, name, capacity)).ShouldBeRefusedAsync(code);

        (await ManagerOfA.RoomsAsync()).Total.Should().Be(0);
    }

    [Fact]
    public async Task ARoomId_IsUsedOnce()
    {
        var roomId = await ManagerOfA.RegisteredAsync(Hotels.A, "101");

        await (await ManagerOfA.RegisterAsync(roomId, Hotels.A, "102")).ShouldBeRefusedAsync("room.already-registered");

        (await ManagerOfA.RoomsAsync()).Items.Should().ContainSingle().Which.Name.Should().Be("101");
    }

    [Fact]
    public async Task WithoutAToken_NothingIsAnswered()
    {
        var anonymous = _system.RoomManagement(null);

        (await anonymous.GetAsync("/api/rooms")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await anonymous.RegisterAsync(Guid.NewGuid(), Hotels.A, "101")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task AUserWithoutTheRole_IsForbidden()
    {
        var roomId = await ManagerOfA.RegisteredAsync(Hotels.A, "101");
        var nobody = _system.RoomManagement(Users.Nobody);

        (await nobody.GetAsync("/api/rooms")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        foreach (var user in new[] { Users.Nobody, Users.ReceptionOfA, Users.PlannerOfA })
        {
            var client = _system.RoomManagement(user);
            (await client.RegisterAsync(Guid.NewGuid(), Hotels.A, "102")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
            (await client.ChangeAsync(roomId, "102")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
            (await client.DeactivateAsync(roomId)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        }

        (await ManagerOfA.RoomsAsync()).Items.Should().ContainSingle().Which.Status.Should().Be("Active");
    }

    [Fact]
    public async Task ARoleInOneHotel_GivesNothingInAnother()
    {
        var roomId = await ManagerOfA.RegisteredAsync(Hotels.A, "101");

        (await ManagerOfB.RegisterAsync(Guid.NewGuid(), Hotels.A, "102")).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // A room of another hotel and a room that does not exist give the same answer.
        var absent = Guid.NewGuid();
        foreach (var (foreign, unknown) in new[]
                 {
                     (await ManagerOfB.ChangeAsync(roomId, "102"), await ManagerOfB.ChangeAsync(absent, "102")),
                     (await ManagerOfB.DeactivateAsync(roomId), await ManagerOfB.DeactivateAsync(absent))
                 })
        {
            foreign.StatusCode.Should().Be(HttpStatusCode.NotFound);
            unknown.StatusCode.Should().Be(HttpStatusCode.NotFound);
            (await DetailAsync(foreign)).Replace(roomId.ToString(), "{id}")
                .Should().Be((await DetailAsync(unknown)).Replace(absent.ToString(), "{id}"));
        }

        (await ManagerOfA.RoomsAsync()).Items.Should().Equal(new RoomView(roomId, Hotels.A, "101", 2, "Active"));
    }

    [Fact]
    public async Task AList_ShowsAndCountsOnlyTheRoomsOfTheCallersHotels()
    {
        foreach (var name in new[] { "103", "101", "102" })
            await ManagerOfA.RegisteredAsync(Hotels.A, name);
        await ManagerOfB.RegisteredAsync(Hotels.B, "201");

        var page = await ManagerOfA.RoomsAsync("?skip=1&take=1");
        page.Total.Should().Be(3);
        page.Items.Should().ContainSingle().Which.Name.Should().Be("102");

        (await ManagerOfB.RoomsAsync()).Items.Should().ContainSingle().Which.Name.Should().Be("201");
        (await ManagerOfA.RoomsAsync($"?hotelId={Hotels.B}")).Total.Should().Be(0);
    }

    [Fact]
    public async Task EveryChangeOfARoom_IsAudited_WithWhoMadeIt()
    {
        var roomId = await ManagerOfA.RegisteredAsync(Hotels.A, "101");
        await (await ManagerOfA.ChangeAsync(roomId, "Suite")).ShouldBeOkAsync();
        await (await ManagerOfA.DeactivateAsync(roomId)).ShouldBeOkAsync();
        await (await ManagerOfA.ChangeAsync(roomId, "Other")).ShouldBeRefusedAsync("room.inactive");
        (await _system.RoomManagement(Users.ReceptionOfA).DeactivateAsync(roomId)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        await Eventually.HoldsAsync(async () =>
        {
            var records = await _system.RoomManagementAuditAsync();
            Of(records, AuditOutcome.Succeeded).Should().BeEquivalentTo(
            [
                ("rooms.register", "room.registered", (string?)$"room:{roomId}", Users.ManagerOfA.Name),
                ("rooms.change", "room.changed", $"room:{roomId}", Users.ManagerOfA.Name),
                ("rooms.deactivate", "room.deactivated", $"room:{roomId}", Users.ManagerOfA.Name)
            ]);
            records.Where(r => r.Outcome == AuditOutcome.Failed).Select(r => (r.Operation, r.ActorId))
                .Should().Equal(("rooms.change", Users.ManagerOfA.Name));
            records.Where(r => r.Outcome == AuditOutcome.Denied).Select(r => (r.Operation, r.ActorId))
                .Should().Equal(("rooms.deactivate", Users.ReceptionOfA.Name));
        });
    }

    private static IEnumerable<(string Operation, string Action, string? Target, string? Actor)> Of(IEnumerable<AuditRecord> records, AuditOutcome outcome) =>
        records.Where(r => r.Outcome == outcome).Select(r => (r.Operation, r.Action, r.Target, r.ActorId));

    private static async Task<string> DetailAsync(HttpResponseMessage response) =>
        System.Text.Json.JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.GetProperty("detail").GetString()!;
}
