extern alias RoomManagementService;

using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using NEvo.Booking.Tests.Scenarios;
using NEvo.Web.Client;
using Status = NEvo.Messaging.EntityFramework.Models.OutboxMessage.OutboxMessageStatus;

namespace NEvo.Booking.Tests.Services;

/// <summary>What only the split setup shows: how each service is composed, and what it does without the others.</summary>
public sealed class ServiceHostTests
{
    private static readonly Days Stay = new(10, 15);

    // Long enough for the repetitions of the resilience handler against a stopped service.
    private static readonly TimeSpan ARestart = TimeSpan.FromSeconds(90);

    [Fact]
    public async Task EachService_IsHealthy_ShowsItsOwnEndpoints_AndHasItsOwnTables()
    {
        await using var system = await ServicesSystem.StartAsync(new(Users.All));

        await (await system.RoomManagement(null).GetAsync("/health")).ShouldBeOkAsync();
        await (await system.Availability(null).GetAsync("/health")).ShouldBeOkAsync();
        var rooms = await system.RoomManagement(null).GetStringAsync("/swagger/v1/swagger.json");
        var availability = await system.Availability(null).GetStringAsync("/swagger/v1/swagger.json");
        await (await system.Reservations(null).GetAsync("/health")).ShouldBeOkAsync();
        var reservations = await system.Reservations(null).GetStringAsync("/swagger/v1/swagger.json");
        // No service calls Reservations.
        reservations.Should().Contain("/api/reservations/confirm").And.NotContain("/api/messages").And.NotContain("/api/rooms");

        rooms.Should().Contain("/api/rooms/deactivate").And.Contain("/api/messages/dispatch").And.NotContain("/api/maintenance");
        availability.Should().Contain("/api/maintenance/cancel").And.Contain("/api/messages/dispatch").And.NotContain("/api/rooms");
        string[] ofEveryService = ["audit_records", "InboxProcessedMessages", "InboxProcessedHandlers", "OutboxMessages"];
        system.RoomsTables().Should().BeEquivalentTo([.. ofEveryService, "Rooms", "Hotels"]);
        system.AvailabilityTables().Should().BeEquivalentTo([.. ofEveryService, "KnownRooms", "Claims", "Maintenances"]);
        system.ReservationsTables().Should().BeEquivalentTo("InboxProcessedMessages", "InboxProcessedHandlers", "OutboxMessages", "Reservations");
    }

    [Fact]
    public async Task ARoom_RegisteredWhileAvailabilityIsStopped_IsKnownAfterItsRestart()
    {
        await using var system = await ServicesSystem.StartAsync(new(Users.All));
        await system.StopAvailabilityAsync();

        var roomId = await system.RoomManagement(Users.ManagerOfA).RegisteredAsync(Hotels.A, "101");
        await Eventually.HoldsAsync(
            async () => (await system.RoomsOutboxAsync()).Should().ContainSingle().Which.Deferrals.Should().BePositive("it was sent in vain"),
            ARestart);
        system.StartAvailability();

        await Eventually.HoldsAsync(
            async () => (await system.Availability(Users.ManagerOfA).FreeRoomsAsync(Stay)).Should().Equal(roomId), ARestart);
        await Eventually.HoldsAsync(async () =>
        {
            var row = (await system.RoomsOutboxAsync()).Should().ContainSingle().Which;
            (row.Status, row.Attempts).Should().Be((Status.Published, 0));
        });
    }

    [Theory]
    [InlineData(BookingRoleSources.LocalRoles)]
    [InlineData(BookingRoleSources.ClaimsRoles)]
    public async Task WithoutAnAnswerFromRoomManagement_TheListShowsTheRoomsWithoutNames(string mode)
    {
        await using var system = await ServicesSystem.StartAsync(new(Users.All)
        {
            Mode = mode,
            // The grant of the settings file goes to nobody, so the question is refused.
            Configure = (rooms, _) => rooms.Values["Authorization:LocalRoles:Grants:0:Principal"] = "service:nobody"
        });
        var reception = system.Reservations(Users.ReceptionOfA);
        var roomId = await system.RoomManagement(Users.ManagerOfA).RegisteredAsync(Hotels.A, "101");
        await Eventually.HoldsAsync(async () =>
            (await system.Availability(Users.ManagerOfA).FreeRoomsAsync(Stay)).Should().Equal(roomId));

        var reservationId = await reception.ReservedAsync(Hotels.A, roomId, Stay);

        var listed = (await reception.ReservationsAsync()).Items.Should().ContainSingle().Which;
        (listed.RoomId, listed.RoomName).Should().Be((roomId, null));
        (await reception.FindAsync(Hotels.A, "Current")).Items.Should().ContainSingle().Which.RoomName.Should().BeNull();
        var one = await reception.ReservationAsync(reservationId);
        (one.RoomId, one.RoomName).Should().Be((roomId, null));
    }

    [Fact]
    public async Task TheTimeToConfirm_IsConfigured()
    {
        await using var system = await ServicesSystem.StartAsync(new(Users.All)
        {
            ConfigureReservations = settings => settings.Values["Reservations:TimeToConfirm"] = "01:00:00"
        });
        var reception = system.Reservations(Users.ReceptionOfA);
        var roomId = await system.RoomManagement(Users.ManagerOfA).RegisteredAsync(Hotels.A, "101");
        await Eventually.HoldsAsync(async () =>
            (await system.Availability(Users.ManagerOfA).FreeRoomsAsync(Stay)).Should().Equal(roomId));

        var reservationId = await reception.ReservedAsync(Hotels.A, roomId, Stay);
        system.Clock.Advance(TimeSpan.FromMinutes(30));

        (await reception.OverdueAsync()).Total.Should().Be(0);
        await (await reception.ConfirmAsync(reservationId)).ShouldBeOkAsync();
    }

    [Fact]
    public async Task ASilentAvailability_EndsAReservation_AfterTheTimeLimit_AndNothingIsStored()
    {
        // Accepts the connection and never answers.
        using var silent = new TcpListener(IPAddress.Loopback, 0);
        silent.Start();
        await using var system = await ServicesSystem.StartAsync(new(Users.All)
        {
            ConfigureReservations = settings =>
            {
                settings.Values["ServiceCalls:Addresses:availability"] = $"http://127.0.0.1:{((IPEndPoint)silent.LocalEndpoint).Port}";
                settings.ProductCallLimits = true;
            }
        });
        var reception = system.Reservations(Users.ReceptionOfA);
        // The first token of a cold identity host can take long, which would add to the time measured below.
        await system.Identity.ServiceTokenAsync("reservations", ExampleIdentityHost.ReservationsSecret);

        var watch = Stopwatch.StartNew();
        var response = await reception.ReserveAsync(Guid.NewGuid(), Hotels.A, Guid.NewGuid(), Stay);
        watch.Stop();

        response.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        // Five seconds for the hold, and five for the release that follows it.
        watch.Elapsed.Should().BeGreaterThan(TimeSpan.FromSeconds(9)).And.BeLessThan(TimeSpan.FromSeconds(19));
        (await reception.ReservationsAsync()).Total.Should().Be(0);
    }

    [Fact]
    public async Task ASlowIdentityHost_EndsTheRequestForAToken_AfterTwoSeconds()
    {
        // Accepts the connection and never answers.
        using var silent = new TcpListener(IPAddress.Loopback, 0);
        silent.Start();
        await using var system = await ServicesSystem.StartAsync(new(Users.All)
        {
            Configure = (rooms, _) =>
            {
                rooms.TokensFromTheIdentityHost = false;
                rooms.ProductTokenLimit = true;
                rooms.Values["ServiceCalls:TokenEndpoint"] = $"http://127.0.0.1:{((IPEndPoint)silent.LocalEndpoint).Port}/connect/token";
            }
        });
        var clients = system.Rooms.Services.GetRequiredService<IHttpClientServiceFactory>();

        var watch = Stopwatch.StartNew();
        var client = await clients.CreateClientAsync("availability");
        watch.Stop();

        client.IsLeft.Should().BeTrue();
        watch.Elapsed.Should().BeGreaterThan(TimeSpan.FromSeconds(1.5)).And.BeLessThan(TimeSpan.FromSeconds(6));
    }
}
