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

    [Fact]
    public async Task ServiceHost_Started_IsHealthyWithItsOwnEndpointsAndTables()
    {
        // Arrange
        await using var system = await ServicesSystem.StartAsync(new(Users.All));

        // Act & Assert
        await (await system.RoomManagement(null).GetAsync("/health")).ShouldBeOkAsync();
        await (await system.Availability(null).GetAsync("/health")).ShouldBeOkAsync();
        var rooms = await system.RoomManagement(null).GetStringAsync("/api/swagger/v1/swagger.json");
        var availability = await system.Availability(null).GetStringAsync("/api/swagger/v1/swagger.json");
        await (await system.Reservations(null).GetAsync("/health")).ShouldBeOkAsync();
        var reservations = await system.Reservations(null).GetStringAsync("/api/swagger/v1/swagger.json");
        // No service calls Reservations.
        reservations.Should().Contain("/api/reservations/confirm").And.NotContain("/internal/").And.NotContain("/api/room-management/");

        rooms.Should().Contain("/api/room-management/rooms/deactivate").And.Contain("/internal/messages/dispatch").And.NotContain("/api/availability/maintenance");
        availability.Should().Contain("/api/availability/maintenance/cancel").And.Contain("/internal/messages/dispatch").And.NotContain("/api/room-management/rooms");
        string[] ofEveryService = ["audit_records", "InboxProcessedMessages", "InboxProcessedHandlers", "OutboxMessages"];
        system.RoomsTables().Should().BeEquivalentTo([.. ofEveryService, "Rooms", "Hotels", "UserOperations"]);
        system.AvailabilityTables().Should().BeEquivalentTo([.. ofEveryService, "KnownRooms", "Claims", "Maintenances"]);
        system.ReservationsTables().Should().BeEquivalentTo("InboxProcessedMessages", "InboxProcessedHandlers", "OutboxMessages", "Reservations", "UserOperations");
    }

    [Fact]
    public async Task RegisterRoom_WhileAvailabilityIsStopped_IsKnownAfterItsRestart()
    {
        // Arrange
        await using var system = await ServicesSystem.StartAsync(new(Users.All));
        await system.StopAvailabilityAsync();

        // Act
        var roomId = await system.RoomManagement(Users.ManagerOfA).RegisteredAsync(Hotels.A, "101");

        // Assert
        await Eventually.HoldsAsync(
            async () => (await system.RoomsOutboxAsync()).Should().ContainSingle().Which.Deferrals.Should().BePositive("it was sent in vain"),
            FailureSteps.ARestart);

        // Act
        system.StartAvailability();

        // Assert
        await Eventually.HoldsAsync(
            async () => (await system.Availability(Users.ManagerOfA).FreeRoomsAsync(Stay)).Should().Equal(roomId), FailureSteps.ARestart);
        await Eventually.HoldsAsync(async () =>
        {
            var row = (await system.RoomsOutboxAsync()).Should().ContainSingle().Which;
            (row.Status, row.Attempts).Should().Be((Status.Published, 0));
        });
    }

    [Theory]
    [InlineData(BookingRoleSources.LocalRoles)]
    [InlineData(BookingRoleSources.ClaimsRoles)]
    public async Task ReservationList_WithoutAnAnswerFromRoomManagement_ShowsRoomsWithoutNames(string mode)
    {
        // Arrange
        await using var system = await ServicesSystem.StartAsync(new(Users.All)
        {
            Mode = mode,
            // The grant of the settings file goes to nobody, so the question is refused.
            Configure = (rooms, _) => rooms.Values["Authorization:LocalRoles:Grants:0:Principal"] = "service:nobody"
        });
        var reception = system.Reservations(Users.ReceptionOfA);
        var roomId = await system.ARoomAsync();

        // Act
        var reservationId = await reception.ReservedAsync(Hotels.A, roomId, Stay);

        // Assert
        var listed = (await reception.ReservationsAsync()).Items.Should().ContainSingle().Which;
        (listed.RoomId, listed.RoomName).Should().Be((roomId, null));
        (await reception.FindAsync(Hotels.A, "Current")).Items.Should().ContainSingle().Which.RoomName.Should().BeNull();
        var one = await reception.ReservationAsync(reservationId);
        (one.RoomId, one.RoomName).Should().Be((roomId, null));
    }

    [Fact]
    public async Task TimeToConfirm_Configured_IsUsed()
    {
        // Arrange
        await using var system = await ServicesSystem.StartAsync(new(Users.All)
        {
            ConfigureReservations = settings => settings.Values["Reservations:TimeToConfirm"] = "01:00:00"
        });
        var reception = system.Reservations(Users.ReceptionOfA);
        var roomId = await system.ARoomAsync();

        // Act
        var reservationId = await reception.ReservedAsync(Hotels.A, roomId, Stay);
        system.Clock.Advance(TimeSpan.FromMinutes(30));

        // Assert
        (await reception.OverdueAsync()).Total.Should().Be(0);
        await (await reception.ConfirmAsync(reservationId)).ShouldBeOkAsync();
    }

    [Fact]
    public async Task Reserve_SilentAvailability_EndsAfterTheTimeLimitAndStoresNothing()
    {
        // Arrange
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

        // Act
        var watch = Stopwatch.StartNew();
        var response = await reception.ReserveAsync(Guid.NewGuid(), Hotels.A, Guid.NewGuid(), Stay);
        watch.Stop();

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        // Five seconds for the hold, and five for the release that follows it.
        watch.Elapsed.Should().BeGreaterThan(TimeSpan.FromSeconds(9)).And.BeLessThan(TimeSpan.FromSeconds(19));
        (await reception.ReservationsAsync()).Total.Should().Be(0);
    }

    [Fact]
    public async Task TokenRequest_SlowIdentityHost_EndsAfterTwoSeconds()
    {
        // Arrange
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

        // Act
        var watch = Stopwatch.StartNew();
        var client = await clients.CreateClientAsync("availability");
        watch.Stop();

        // Assert
        client.IsLeft.Should().BeTrue();
        watch.Elapsed.Should().BeGreaterThan(TimeSpan.FromSeconds(1.5)).And.BeLessThan(TimeSpan.FromSeconds(6));
    }
}
