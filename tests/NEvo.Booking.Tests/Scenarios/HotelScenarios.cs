using System.Net;
using System.Text.Json;
using FluentAssertions;
using NEvo.Audit;

namespace NEvo.Booking.Tests.Scenarios;

/// <summary>The scenarios of the hotels of RoomManagement. Each setup of the system derives a class and starts the system.</summary>
public abstract class HotelScenarios : IAsyncLifetime
{
    private static readonly User ManagerOfAAndB = new("manager-a-b", "hotel-manager", Hotels.A, Hotels.B);

    // The only way to the refusal of an empty id where no user has the right for all hotels.
    private static readonly User ManagerOfNoId = new("manager-no-id", "hotel-manager", Guid.Empty);

    private IBookingSystem _system = default!;

    protected abstract Task<IBookingSystem> StartAsync(IReadOnlyList<User> users);

    public async Task InitializeAsync() => _system = await StartAsync([.. Users.All, ManagerOfAAndB, ManagerOfNoId]);

    public async Task DisposeAsync() => await _system.DisposeAsync();

    private HttpClient ManagerOfA => _system.RoomManagement(Users.ManagerOfA);

    private HttpClient ManagerOfB => _system.RoomManagement(Users.ManagerOfB);

    [Fact]
    public async Task AHotel_GetsAName_IsRenamed_Deleted_AndNamedAgain()
    {
        (await ManagerOfA.HotelsAsync()).Total.Should().Be(0);

        await (await ManagerOfA.AddHotelAsync(Hotels.A, "Hotel A")).ShouldBeOkAsync();
        (await ManagerOfA.HotelsAsync()).Items.Should().Equal(new HotelView(Hotels.A, "Hotel A"));

        await (await ManagerOfA.RenameHotelAsync(Hotels.A, " Hotel Baltic ")).ShouldBeOkAsync();
        (await ManagerOfA.HotelsAsync()).Items.Should().Equal(new HotelView(Hotels.A, " Hotel Baltic "));

        await (await ManagerOfA.DeleteHotelAsync(Hotels.A)).ShouldBeOkAsync();
        (await ManagerOfA.HotelsAsync()).Total.Should().Be(0);
        (await ManagerOfA.RenameHotelAsync(Hotels.A, "Gone")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await ManagerOfA.DeleteHotelAsync(Hotels.A)).StatusCode.Should().Be(HttpStatusCode.NotFound);

        await (await ManagerOfA.AddHotelAsync(Hotels.A, "Hotel A")).ShouldBeOkAsync();
        (await ManagerOfA.HotelsAsync()).Items.Should().Equal(new HotelView(Hotels.A, "Hotel A"));
    }

    [Fact]
    public async Task AWrongName_OrAHotelThatIsThere_IsRefused_AndNothingChanges()
    {
        var longest = new string('a', 100);

        await (await ManagerOfA.AddHotelAsync(Hotels.A, "  ")).ShouldBeRefusedAsync("hotel.invalid-name");
        await (await ManagerOfA.AddHotelAsync(Hotels.A, longest + "a")).ShouldBeRefusedAsync("hotel.name-too-long");
        (await ManagerOfA.HotelsAsync()).Total.Should().Be(0);
        await (await ManagerOfA.AddHotelAsync(Hotels.A, longest)).ShouldBeOkAsync();

        await (await ManagerOfA.AddHotelAsync(Hotels.A, "Other")).ShouldBeRefusedAsync("hotel.already-added");
        await (await ManagerOfA.AddHotelAsync(Hotels.A, "")).ShouldBeRefusedAsync("hotel.already-added");
        await (await ManagerOfA.RenameHotelAsync(Hotels.A, "")).ShouldBeRefusedAsync("hotel.invalid-name");
        await (await ManagerOfA.RenameHotelAsync(Hotels.A, longest + "a")).ShouldBeRefusedAsync("hotel.name-too-long");
        await (await _system.RoomManagement(ManagerOfNoId).AddHotelAsync(Guid.Empty, "Nowhere")).ShouldBeRefusedAsync("hotel.missing-id");

        (await ManagerOfA.HotelsAsync()).Items.Should().Equal(new HotelView(Hotels.A, longest));
    }

    [Fact]
    public async Task AHotelWithARoom_AlsoOneOutOfUse_IsNotDeleted()
    {
        await (await ManagerOfA.AddHotelAsync(Hotels.A, "Hotel A")).ShouldBeOkAsync();
        var roomId = await ManagerOfA.RegisteredAsync(Hotels.A, "101");

        await (await ManagerOfA.DeleteHotelAsync(Hotels.A)).ShouldBeRefusedAsync("hotel.has-rooms");
        await (await ManagerOfA.DeactivateAsync(roomId)).ShouldBeOkAsync();
        await (await ManagerOfA.DeleteHotelAsync(Hotels.A)).ShouldBeRefusedAsync("hotel.has-rooms");

        (await ManagerOfA.HotelsAsync()).Items.Should().Equal(new HotelView(Hotels.A, "Hotel A"));
    }

    [Fact]
    public async Task ARoom_IsRegistered_InAHotelThatIsNotInTheList()
    {
        var roomId = await ManagerOfA.RegisteredAsync(Hotels.A, "101");

        (await ManagerOfA.RoomsAsync()).Items.Should().ContainSingle().Which.RoomId.Should().Be(roomId);
        (await ManagerOfA.HotelsAsync()).Total.Should().Be(0);
    }

    [Fact]
    public async Task Reception_ReadsTheName_AndNobodyWithoutTheRightChangesIt()
    {
        await (await ManagerOfA.AddHotelAsync(Hotels.A, "Hotel A")).ShouldBeOkAsync();
        var expected = new HotelView(Hotels.A, "Hotel A");

        foreach (var user in new[] { Users.ReceptionOfA, Users.PlannerOfA })
        {
            var client = _system.RoomManagement(user);
            (await client.HotelsAsync()).Items.Should().Equal(expected);
            (await client.AddHotelAsync(Hotels.A, "Other")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
            (await client.RenameHotelAsync(Hotels.A, "Other")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
            (await client.DeleteHotelAsync(Hotels.A)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        }

        (await _system.RoomManagement(Users.Nobody).GetAsync("/api/hotels")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var anonymous = _system.RoomManagement(null);
        (await anonymous.GetAsync("/api/hotels")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await anonymous.AddHotelAsync(Hotels.A, "Other")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await ManagerOfA.HotelsAsync()).Items.Should().Equal(expected);
    }

    [Fact]
    public async Task AnotherHotel_IsForbiddenToAdd_AndNotFoundToRenameOrDelete()
    {
        await (await ManagerOfA.AddHotelAsync(Hotels.A, "Hotel A")).ShouldBeOkAsync();

        (await ManagerOfB.AddHotelAsync(Hotels.A, "Mine")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await ManagerOfB.AddHotelAsync(Guid.NewGuid(), "New")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await ManagerOfB.HotelsAsync()).Total.Should().Be(0);

        var absent = Guid.NewGuid();
        foreach (var (foreign, unknown) in new[]
                 {
                     (await ManagerOfB.RenameHotelAsync(Hotels.A, "Mine"), await ManagerOfB.RenameHotelAsync(absent, "Mine")),
                     (await ManagerOfB.DeleteHotelAsync(Hotels.A), await ManagerOfB.DeleteHotelAsync(absent))
                 })
        {
            foreign.StatusCode.Should().Be(HttpStatusCode.NotFound);
            unknown.StatusCode.Should().Be(HttpStatusCode.NotFound);
            (await DetailAsync(foreign)).Replace(Hotels.A.ToString(), "{id}")
                .Should().Be((await DetailAsync(unknown)).Replace(absent.ToString(), "{id}"));
        }

        (await ManagerOfA.HotelsAsync()).Items.Should().Equal(new HotelView(Hotels.A, "Hotel A"));
    }

    [Fact]
    public async Task TheList_IsByName_AndShowsAndCountsOnlyTheHotelsOfTheCaller()
    {
        var both = _system.RoomManagement(ManagerOfAAndB);
        await (await both.AddHotelAsync(Hotels.A, "Zenith")).ShouldBeOkAsync();
        await (await both.AddHotelAsync(Hotels.B, "Baltic")).ShouldBeOkAsync();

        (await both.HotelsAsync()).Items.Should().Equal(new HotelView(Hotels.B, "Baltic"), new HotelView(Hotels.A, "Zenith"));
        var page = await both.HotelsAsync("?skip=1&take=1");
        page.Total.Should().Be(2);
        page.Items.Should().Equal(new HotelView(Hotels.A, "Zenith"));

        var ofA = await ManagerOfA.HotelsAsync();
        ofA.Total.Should().Be(1);
        ofA.Items.Should().Equal(new HotelView(Hotels.A, "Zenith"));
    }

    [Fact]
    public async Task EveryChangeOfAHotel_IsAudited_WithWhoMadeIt()
    {
        await (await ManagerOfA.AddHotelAsync(Hotels.A, "Hotel A")).ShouldBeOkAsync();
        await (await ManagerOfA.RenameHotelAsync(Hotels.A, "Hotel Baltic")).ShouldBeOkAsync();
        await (await ManagerOfA.DeleteHotelAsync(Hotels.A)).ShouldBeOkAsync();

        await Eventually.HoldsAsync(async () =>
        {
            var records = await _system.RoomManagementAuditAsync();
            var target = $"hotel:{Hotels.A}";
            records.Where(r => r.Outcome == AuditOutcome.Succeeded).Select(r => (r.Operation, r.Action, r.Target, r.ActorId))
                .Should().BeEquivalentTo(
                [
                    ("hotels.add", "hotel.added", (string?)target, (string?)Users.ManagerOfA.Name),
                    ("hotels.rename", "hotel.renamed", target, Users.ManagerOfA.Name),
                    ("hotels.delete", "hotel.deleted", target, Users.ManagerOfA.Name)
                ]);
        });
    }

    private static async Task<string> DetailAsync(HttpResponseMessage response) =>
        JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.GetProperty("detail").GetString()!;
}
