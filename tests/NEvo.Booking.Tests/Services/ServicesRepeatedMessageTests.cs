using System.Net.Http.Headers;
using System.Text;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NEvo.Booking.Availability;
using NEvo.Booking.Availability.Contracts;
using NEvo.Booking.Availability.Persistence;
using NEvo.Booking.Reservations.Contracts;
using NEvo.Booking.RoomManagement.Contracts;
using NEvo.Booking.ServiceHosting;
using NEvo.Booking.Tests.Scenarios;
using NEvo.Messaging.EntityFramework.Models;
using Status = NEvo.Messaging.EntityFramework.Models.OutboxMessage.OutboxMessageStatus;
using static NEvo.Booking.Tests.Scenarios.FailureSteps;

namespace NEvo.Booking.Tests.Services;

/// <summary>
/// A message that arrives twice changes its receiver once. The handlers of some messages can be repeated without harm, so these
/// tests look at the inbox itself, and not only at rooms and claims. In one host no message is delivered, so it cannot happen there.
/// </summary>
public sealed class ServicesRepeatedMessageTests
{
    [Fact]
    public async Task Dispatch_EveryMessageSentAgain_ChangesAvailabilityOnce()
    {
        // Arrange
        var reservations = new Network();
        var rooms = new Network();
        var commands = new DispatchProbe();
        await using var system = await ServicesSystem.StartAsync(new(Users.All)
        {
            Configure = (roomManagement, _) => roomManagement.Services = rooms.Use,
            ConfigureReservations = settings => settings.Services = services =>
            {
                reservations.Use(services);
                commands.Use(services);
            }
        });
        var reception = system.Reservations(Users.ReceptionOfA);
        var roomId = await system.ARoomAsync("101");
        var closedRoom = await system.ARoomAsync("102");
        await (await system.RoomManagement(Users.ManagerOfA).DeactivateAsync(closedRoom)).ShouldBeOkAsync();
        var reservationId = await system.AConfirmedReservationAsync(roomId, Stay);
        await (await reception.ChangePeriodAsync(reservationId, Later)).ShouldBeOkAsync();
        await (await reception.WithdrawChangeAsync(reservationId)).ShouldBeOkAsync();
        commands.FailAfter = typeof(HoldRoom); // so that a hold is released too
        await reception.ReserveAsync(Guid.NewGuid(), Hotels.A, roomId, new(26, 30));
        await (await reception.CancelAsync(reservationId)).ShouldBeOkAsync();
        await system.ShouldBecomeFreeAsync(roomId, Stay);
        await Eventually.HoldsAsync(() =>
        {
            reservations.Sent.Select(m => m.Type).Should().Contain([nameof(PeriodGivenUp), nameof(ReservationCancelled)]);
            rooms.Sent.Select(m => m.Type).Should().Contain(nameof(RoomDeactivated));
            return Task.CompletedTask;
        });

        var messages = reservations.Sent.Concat(rooms.Sent).DistinctBy(m => m.MessageId).ToList();
        messages.Select(m => m.Type).Distinct().Should().BeEquivalentTo(
            nameof(HoldRoom), nameof(ConfirmClaim), nameof(ReleaseHold), nameof(PeriodGivenUp), nameof(ReservationCancelled),
            nameof(RoomRegistered), nameof(RoomDeactivated));
        // A message is recorded when it is sent, so its delivery may still be under way.
        await Eventually.HoldsAsync(() => ShouldHaveOneInboxRowEachAsync(system, messages.Count), ARestart);
        var claims = await ClaimsAsync(system);

        using var client = system.AvailabilityHost.Client(
            await system.Identity.ServiceTokenAsync("reservations", ExampleIdentityHost.ReservationsSecret));
        using var roomsClient = system.AvailabilityHost.Client(
            await system.Identity.ServiceTokenAsync("roommanagement", ExampleIdentityHost.RoomManagementSecret));

        // Act
        for (var time = 0; time < 3; time++)
        {
            foreach (var message in messages)
            {
                var sender = rooms.Sent.Any(m => m.MessageId == message.MessageId) ? roomsClient : client;
                await (await sender.PostAsync("/internal/messages/dispatch", Json(message.Body))).ShouldBeOkAsync();
            }
        }

        // Assert
        await ShouldHaveOneInboxRowEachAsync(system, messages.Count);
        (await ClaimsAsync(system)).Should().Be(claims, "a repeated hold would have claimed the room again");
        await system.ShouldBeFreeAsync(roomId, Stay);
        (await system.Availability(Users.ManagerOfA).FreeRoomsAsync(Stay)).Should().Equal(roomId);
    }

    /// <summary>The event is handled, its answer is lost, and the outbox of the sender delivers it again.</summary>
    [Fact]
    public async Task Outbox_EventWhoseAnswerIsLost_IsDeliveredAgainAndHandledOnce()
    {
        // Arrange
        await using var broken = await ServicesFailureSystem.StartAsync();
        var system = broken.System;
        var roomId = await system.ARoomAsync();
        var reservationId = await system.AConfirmedReservationAsync(roomId, Stay);
        var received = await InboxRowsAsync(system);
        broken.Network.Rule = type => type == nameof(ReservationCancelled) ? Answer.Lost : Answer.Arrives;

        // Act
        await (await broken.Reception.CancelAsync(reservationId)).ShouldBeOkAsync();

        // Assert
        // The outbox has given up the whole delivery, the repetitions of the HTTP client included.
        await Eventually.HoldsAsync(
            async () => (await CancellationRowAsync(system)).Deferrals.Should().BePositive(), ARestart);
        await system.ShouldBeFreeAsync(roomId, Stay);
        var lost = broken.Network.SentOf(nameof(ReservationCancelled)).Count;
        broken.Network.Rule = null;

        await Eventually.HoldsAsync(
            async () => (await CancellationRowAsync(system)).Status.Should().Be(Status.Published), ARestart);
        broken.Network.SentOf(nameof(ReservationCancelled)).Count.Should().BeGreaterThan(lost);
        broken.Network.SentOf(nameof(ReservationCancelled)).Select(m => m.MessageId).Distinct().Should().ContainSingle();
        (await InboxRowsAsync(system)).Should().Be((received.Messages + 1, received.Handlers + 1));
    }

    private static async Task<OutboxMessage> CancellationRowAsync(ServicesSystem system)
    {
        await using var scope = system.ReservationsHost.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<MessagingDbContext>().OutboxMessages.AsNoTracking().SingleAsync();
    }

    private static StringContent Json(string body) => new(body, Encoding.UTF8, new MediaTypeHeaderValue("application/json"));

    private static async Task ShouldHaveOneInboxRowEachAsync(ServicesSystem system, int messages) =>
        (await InboxRowsAsync(system)).Should().Be((messages, messages));

    private static async Task<(int Messages, int Handlers)> InboxRowsAsync(ServicesSystem system)
    {
        await using var scope = system.AvailabilityHost.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<MessagingDbContext>().Database;
        return (
            await database.SqlQueryRaw<int>("SELECT COUNT(*) AS Value FROM InboxProcessedMessages").SingleAsync(),
            await database.SqlQueryRaw<int>("SELECT COUNT(*) AS Value FROM InboxProcessedHandlers").SingleAsync());
    }

    private static async Task<int> ClaimsAsync(ServicesSystem system)
    {
        await using var scope = system.AvailabilityHost.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AvailabilityDbContext>();
        return await db.Rooms.SelectMany(room => room.Claims).CountAsync();
    }
}
