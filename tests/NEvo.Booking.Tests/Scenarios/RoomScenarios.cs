using System.Net;
using FluentAssertions;
using NEvo.Audit;
using NEvo.Audit.EntityFramework;

namespace NEvo.Booking.Tests.Scenarios;

/// <summary>The scenarios of RoomManagement. Each setup of the system derives a class and starts the system.</summary>
public abstract partial class RoomScenarios : IAsyncLifetime
{
    private IBookingSystem _system = default!;

    protected abstract Task<IBookingSystem> StartAsync(IReadOnlyList<User> users);

    public async Task InitializeAsync() => _system = await StartAsync(Users.All);

    public async Task DisposeAsync() => await _system.DisposeAsync();

    private HttpClient ManagerOfA => _system.RoomManagement(Users.ManagerOfA);

    private HttpClient ManagerOfB => _system.RoomManagement(Users.ManagerOfB);

    [Fact]
    public async Task RoomList_RegisteredRoom_IsShownToTheStaffOfItsHotel()
    {
        // Arrange
        var roomId = await ManagerOfA.RegisteredAsync(Hotels.A, "101");

        // Act & Assert
        var expected = new RoomView(roomId, Hotels.A, "101", 2, "Active");
        foreach (var user in new[] { Users.ManagerOfA, Users.ReceptionOfA, Users.PlannerOfA })
        {
            var room = (await _system.RoomManagement(user).RoomsAsync()).Items.Should().ContainSingle().Subject;
            room.Should().BeEquivalentTo(expected, o => o.Excluding(r => r.Version));
            Guid.TryParse(room.Version, out _).Should().BeTrue();
        }
    }

    [Fact]
    public async Task Room_ChangedThenDeactivated_StaysAsItIs()
    {
        // Arrange
        var roomId = await ManagerOfA.RegisteredAsync(Hotels.A, "101");

        // Act
        await (await ManagerOfA.ChangeAsync(roomId, "Suite", 4)).ShouldBeOkAsync();
        await (await ManagerOfA.DeactivateAsync(roomId)).ShouldBeOkAsync();

        // Assert
        await (await ManagerOfA.ChangeAsync(roomId, "Other", 1)).ShouldBeRefusedAsync("room.inactive");
        await (await ManagerOfA.DeactivateAsync(roomId)).ShouldBeRefusedAsync("room.inactive");
        (await ManagerOfA.RoomsAsync()).Items.Should().ContainSingle()
            .Which.Should().BeEquivalentTo(new RoomView(roomId, Hotels.A, "Suite", 4, "Inactive"), o => o.Excluding(r => r.Version));
    }

    [Theory]
    [InlineData("", 2, "room.invalid-name")]
    [InlineData("101", 0, "room.invalid-capacity")]
    public async Task RegisterRoom_WithoutNameOrCapacity_IsRefusedAndNothingIsStored(string name, int capacity, string code)
    {
        // Act
        await (await ManagerOfA.RegisterAsync(Guid.NewGuid(), Hotels.A, name, capacity)).ShouldBeRefusedAsync(code);

        // Assert
        (await ManagerOfA.RoomsAsync()).Total.Should().Be(0);
    }

    [Fact]
    public async Task RegisterRoom_UsedId_IsRefused()
    {
        // Arrange
        var roomId = await ManagerOfA.RegisteredAsync(Hotels.A, "101");

        // Act
        await (await ManagerOfA.RegisterAsync(roomId, Hotels.A, "102")).ShouldBeRefusedAsync("room.already-registered");

        // Assert
        (await ManagerOfA.RoomsAsync()).Items.Should().ContainSingle().Which.Name.Should().Be("101");
    }

    [Fact]
    public async Task RoomApi_WithoutAToken_Is401()
    {
        // Arrange
        var anonymous = _system.RoomManagement(null);

        // Act & Assert
        (await anonymous.GetAsync("/api/room-management/rooms")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await anonymous.RegisterAsync(Guid.NewGuid(), Hotels.A, "101")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task RoomApi_UserWithoutTheRole_IsForbidden()
    {
        // Arrange
        var roomId = await ManagerOfA.RegisteredAsync(Hotels.A, "101");
        var nobody = _system.RoomManagement(Users.Nobody);

        // Act & Assert
        (await nobody.GetAsync("/api/room-management/rooms")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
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
    public async Task Room_RoleInOneHotel_GivesNothingInAnother()
    {
        // Arrange
        var roomId = await ManagerOfA.RegisteredAsync(Hotels.A, "101");

        // Act & Assert
        (await ManagerOfB.RegisterAsync(Guid.NewGuid(), Hotels.A, "102")).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Naming hotel A without the right is 403; naming hotel B for a room of hotel A is 404, same as an absent room.
        (await ManagerOfB.ChangeAsync(roomId, "102", hotelId: Hotels.A)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await ManagerOfB.DeactivateAsync(roomId, hotelId: Hotels.A)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var absent = Guid.NewGuid();
        foreach (var (foreign, unknown) in new[]
                 {
                     (await ManagerOfB.ChangeAsync(roomId, "102", hotelId: Hotels.B), await ManagerOfB.ChangeAsync(absent, "102", hotelId: Hotels.B)),
                     (await ManagerOfB.DeactivateAsync(roomId, hotelId: Hotels.B), await ManagerOfB.DeactivateAsync(absent, hotelId: Hotels.B))
                 })
        {
            foreign.StatusCode.Should().Be(HttpStatusCode.NotFound);
            unknown.StatusCode.Should().Be(HttpStatusCode.NotFound);
            (await foreign.ProblemDetailAsync()).Replace(roomId.ToString(), "{id}")
                .Should().Be((await unknown.ProblemDetailAsync()).Replace(absent.ToString(), "{id}"));
        }

        (await ManagerOfA.RoomsAsync()).Items.Should().ContainSingle()
            .Which.Should().BeEquivalentTo(new RoomView(roomId, Hotels.A, "101", 2, "Active"), o => o.Excluding(r => r.Version));
    }

    [Fact]
    public async Task RoomList_Paged_ShowsAndCountsOnlyTheRoomsOfTheCallersHotels()
    {
        // Arrange
        foreach (var name in new[] { "103", "101", "102" })
            await ManagerOfA.RegisteredAsync(Hotels.A, name);
        await ManagerOfB.RegisteredAsync(Hotels.B, "201");

        // Act & Assert
        var page = await ManagerOfA.RoomsAsync("?skip=1&take=1");
        page.Total.Should().Be(3);
        page.Items.Should().ContainSingle().Which.Name.Should().Be("102");

        (await ManagerOfB.RoomsAsync()).Items.Should().ContainSingle().Which.Name.Should().Be("201");
        (await ManagerOfA.RoomsAsync($"?hotelId={Hotels.B}")).Total.Should().Be(0);
    }

    [Fact]
    public async Task Room_EveryChange_IsAuditedWithWhoMadeIt()
    {
        // Act
        var roomId = await ManagerOfA.RegisteredAsync(Hotels.A, "101");
        await (await ManagerOfA.ChangeAsync(roomId, "Suite")).ShouldBeOkAsync();
        await (await ManagerOfA.DeactivateAsync(roomId)).ShouldBeOkAsync();
        await (await ManagerOfA.ChangeAsync(roomId, "Other")).ShouldBeRefusedAsync("room.inactive");
        (await _system.RoomManagement(Users.ReceptionOfA).DeactivateAsync(roomId)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Assert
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
}
