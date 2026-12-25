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

        rooms.Should().Contain("/api/rooms/deactivate").And.Contain("/api/messages/dispatch").And.NotContain("/api/maintenance");
        availability.Should().Contain("/api/maintenance/cancel").And.Contain("/api/messages/dispatch").And.NotContain("/api/rooms");
        string[] ofEveryService = ["audit_records", "InboxProcessedMessages", "InboxProcessedHandlers", "OutboxMessages"];
        system.RoomsTables().Should().BeEquivalentTo([.. ofEveryService, "Rooms"]);
        system.AvailabilityTables().Should().BeEquivalentTo([.. ofEveryService, "KnownRooms", "Claims", "Maintenances"]);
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
