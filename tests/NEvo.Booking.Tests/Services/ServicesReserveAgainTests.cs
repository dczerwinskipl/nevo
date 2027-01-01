using System.Net;
using System.Text;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NEvo.Booking.Availability;
using NEvo.Booking.Availability.Contracts;
using NEvo.Booking.Availability.Domain;
using NEvo.Booking.Availability.Persistence;
using NEvo.Booking.ServiceHosting;
using NEvo.Booking.Tests.Scenarios;
using static NEvo.Booking.Tests.Scenarios.FailureSteps;

namespace NEvo.Booking.Tests.Services;

/// <summary>
/// The failure table of "Reserve again" between services: Reservations has both changes or none, and what Availability holds
/// afterwards. <c>MonolithReserveAgainTests</c> shows the same moments in one host.
/// </summary>
public sealed class ServicesReserveAgainTests
{
    [Fact]
    public async Task ReserveAgain_OutdatedVersion_AsksAvailabilityNothing()
    {
        // Arrange
        await using var broken = await ServicesFailureSystem.StartAsync();
        var system = broken.System;
        var request = (await system.RanOutAsync(await system.ARoomAsync(), Stay))[0] with { Version = Guid.NewGuid() };
        var asked = broken.Network.SentOf(nameof(HoldRoom)).Count;

        // Act
        var response = await broken.Reception.ReserveAgainAsync(request);

        // Assert
        await response.ShouldBeRefusedAsync("concurrency-conflict");
        broken.Network.SentOf(nameof(HoldRoom)).Should().HaveCount(asked);
        await system.ShouldBeAsync(request.ReservationId, "Pending", Stay);
    }

    [Fact]
    public async Task ReserveAgain_AvailabilityStopped_StoresNothingAndSucceedsAfterTheRestart()
    {
        // Arrange
        await using var broken = await ServicesFailureSystem.StartAsync();
        var system = broken.System;
        var request = (await system.RanOutAsync(await system.ARoomAsync(), Stay))[0];
        await system.StopAvailabilityAsync();

        // Act
        var response = await broken.Reception.ReserveAgainAsync(request);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        (await broken.Reception.ReservationsAsync()).Total.Should().Be(1);
        await system.ShouldBeAsync(request.ReservationId, "Pending", Stay);

        system.StartAvailability();
        await Eventually.HoldsAsync(async () => await (await broken.Reception.ReserveAgainAsync(request)).ShouldBeOkAsync(), ARestart);
        await system.ShouldBeAsync(request.NewReservationId, "Pending", Stay);
    }

    [Theory]
    [InlineData("lost")]
    [InlineData("never")]
    public async Task ReserveAgain_NoAnswerToTheHold_ReleasesItAndStoresNothing(string answer)
    {
        // Arrange
        await using var broken = await ServicesFailureSystem.StartAsync();
        var system = broken.System;
        var roomId = await system.ARoomAsync();
        var request = (await system.RanOutAsync(roomId, Stay))[0];
        broken.Network.Rule = type => type != nameof(HoldRoom) ? Answer.Arrives : answer == "lost" ? Answer.Lost : Answer.Never;

        // Act
        var response = await broken.Reception.ReserveAgainAsync(request);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        (await broken.Reception.ReservationsAsync()).Total.Should().Be(1);
        await system.ShouldBeAsync(request.ReservationId, "Pending", Stay);
        await system.ShouldBeFreeAsync(roomId, Stay);
    }

    [Fact]
    public async Task ReserveAgain_NoAnswerToTheHoldAndNoRelease_LeavesTheHoldUntilItsTimeIsOver()
    {
        // Arrange
        await using var broken = await ServicesFailureSystem.StartAsync();
        var system = broken.System;
        var roomId = await system.ARoomAsync();
        var request = (await system.RanOutAsync(roomId, Stay))[0];
        broken.Network.Rule = type => type == nameof(HoldRoom) ? Answer.Lost : Answer.Arrives;
        broken.Commands.SkipRelease = true;

        // Act
        (await broken.Reception.ReserveAgainAsync(request)).StatusCode.Should().Be(HttpStatusCode.InternalServerError);

        // Assert
        await system.ShouldBeAsync(request.ReservationId, "Pending", Stay);
        await system.ShouldBeTakenAsync(roomId, Stay);
        system.Clock.Advance(MoreThanTheTimeToConfirm);
        await system.ShouldBeFreeAsync(roomId, Stay);
    }

    /// <summary>"error": the handler releases the hold. "crash": the process stops, and nothing releases it.</summary>
    [Theory]
    [InlineData("error")]
    [InlineData("crash")]
    [InlineData("commit")]
    public async Task ReserveAgain_FailureAfterTheHold_StoresNothingAndTheHoldEndsByItself(string failure)
    {
        // Arrange
        var commit = new FailBeforeCommit();
        await using var broken = await ServicesFailureSystem.StartAsync(settings => settings.Interceptors = [commit]);
        var system = broken.System;
        var roomId = await system.ARoomAsync();
        var request = (await system.RanOutAsync(roomId, Stay))[0];
        (broken.Commands.FailAfter, broken.Commands.SkipRelease) = (failure == "commit" ? null : typeof(HoldRoom), failure == "crash");
        commit.Armed = failure == "commit";

        // Act
        var response = await broken.Reception.ReserveAgainAsync(request);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        (await broken.Reception.ReservationsAsync()).Total.Should().Be(1);
        await system.ShouldBeAsync(request.ReservationId, "Pending", Stay);
        if (failure == "error")
        {
            await system.ShouldBeFreeAsync(roomId, Stay);
        }
        else
        {
            await system.ShouldBeTakenAsync(roomId, Stay);
        }

        system.Clock.Advance(MoreThanTheTimeToConfirm);
        await system.ShouldBeFreeAsync(roomId, Stay);
    }

    /// <summary>T46: the same identity again, with the same contents and with those of another reservation and other days.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ReserveAgain_RetriedAfterLeftHold_HoldsAndConfirmsStoredDays(bool sameContents)
    {
        // Arrange
        await using var broken = await ServicesFailureSystem.StartAsync();
        var system = broken.System;
        var roomId = await system.ARoomAsync();
        var requests = await system.RanOutAsync(roomId, Stay, Later);
        var first = requests[0];
        var second = sameContents ? first : requests[1] with { OperationId = first.OperationId };
        var days = sameContents ? Stay : Later;
        (broken.Commands.FailAfter, broken.Commands.SkipRelease) = (typeof(HoldRoom), true);
        (await broken.Reception.ReserveAgainAsync(first)).StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        (broken.Commands.FailAfter, broken.Commands.SkipRelease) = (null, false);

        // Act
        await (await broken.Reception.ReserveAgainAsync(second)).ShouldBeOkAsync();

        // Assert
        await system.ShouldBeAsync(second.NewReservationId, "Pending", days);
        await system.ShouldBeAsync(second.ReservationId, "Cancelled", days);
        await (await broken.Reception.ConfirmAsync(second.NewReservationId)).ShouldBeOkAsync();
        system.Clock.Advance(MoreThanTheTimeToConfirm);
        await system.ShouldBeTakenAsync(roomId, days);
        if (!sameContents)
        {
            await system.ShouldBeFreeAsync(roomId, Stay);
        }
    }

    /// <summary>T47: the messages of the first try arrive once more.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReserveAgain_LateMessagesFromFirstTryInEitherOrder_LeaveSecondTryConfirmable(bool releaseFirst)
    {
        // Arrange
        await using var broken = await ServicesFailureSystem.StartAsync();
        var system = broken.System;
        var roomId = await system.ARoomAsync();
        var request = (await system.RanOutAsync(roomId, Stay))[0];
        var holdsBefore = broken.Network.SentOf(nameof(HoldRoom)).Count;
        (broken.Commands.FailAfter, broken.Commands.SkipRelease) = (typeof(HoldRoom), true);
        (await broken.Reception.ReserveAgainAsync(request)).StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        var firstHold = broken.Network.SentOf(nameof(HoldRoom)).Skip(holdsBefore).First().Body;
        (broken.Commands.FailAfter, broken.Commands.SkipRelease) = (null, false);
        await (await broken.Reception.ReserveAgainAsync(request)).ShouldBeOkAsync();

        var lateHold = LateMessages.WithFreshMessageId(firstHold);
        var lateRelease = LateMessages.ReleaseHoldEnvelope(LateMessages.ExtractHoldId(firstHold));
        using var availability = system.AvailabilityHost.Client(
            await system.Identity.ServiceTokenAsync("reservations", ExampleIdentityHost.ReservationsSecret));

        // Act
        foreach (var body in releaseFirst ? [lateRelease, lateHold] : new[] { lateHold, lateRelease })
        {
            using var content = new StringContent(body, Encoding.UTF8, "application/json");
            await (await availability.PostAsync("/internal/messages/dispatch", content)).ShouldBeOkAsync();
        }

        // Assert
        await system.ShouldBeTakenAsync(roomId, Stay);
        await (await broken.Reception.ConfirmAsync(request.NewReservationId)).ShouldBeOkAsync();
        system.Clock.Advance(MoreThanTheTimeToConfirm);
        await system.ShouldBeTakenAsync(roomId, Stay);
    }

    [Fact]
    public async Task ReserveAgain_EventOfTheFormerArrivingLate_DoesNotBlockTheNewOne()
    {
        // Arrange
        await using var broken = await ServicesFailureSystem.StartAsync();
        var system = broken.System;
        var roomId = await system.ARoomAsync();
        var request = (await system.RanOutAsync(roomId, Stay))[0];
        var pause = system.Saves.PauseNextEventSave();

        // Act
        await (await broken.Reception.ReserveAgainAsync(request)).ShouldBeOkAsync();
        await pause.Reached.WaitAsync(TimeSpan.FromSeconds(60));

        // Assert: Availability has not removed the former claim yet.
        await system.ShouldBeTakenAsync(roomId, Stay);
        await (await broken.Reception.ConfirmAsync(request.NewReservationId)).ShouldBeOkAsync();
        pause.Release();
        await Eventually.HoldsAsync(async () => (await ClaimsOfAsync(system, request.ReservationId)).Should().Be(0));
        system.Clock.Advance(MoreThanTheTimeToConfirm);
        await system.ShouldBeTakenAsync(roomId, Stay);
    }

    private static async Task<int> ClaimsOfAsync(ServicesSystem system, Guid reservationId)
    {
        await using var scope = system.AvailabilityHost.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AvailabilityDbContext>();
        var id = new ReservationId(reservationId);
        return await db.Rooms.SelectMany(room => room.Claims).CountAsync(claim => claim.ReservationId == id);
    }

    /// <summary>K9: Availability has confirmed the former one, and Reservations never learned it.</summary>
    [Fact]
    public async Task ReserveAgain_RoomFirmlyTakenByLostConfirmationOfTheFormer_IsRefusedAndChangesNothing()
    {
        // Arrange
        await using var broken = await ServicesFailureSystem.StartAsync();
        var system = broken.System;
        var roomId = await system.ARoomAsync();
        var reservationId = await broken.Reception.ReservedAsync(Hotels.A, roomId, Stay);
        broken.Network.Rule = type => type == nameof(ConfirmClaim) ? Answer.Lost : Answer.Arrives;
        (await broken.Reception.ConfirmAsync(reservationId)).StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        broken.Network.Rule = null;
        system.Clock.Advance(MoreThanTheTimeToConfirm);
        var version = Guid.Parse((await broken.Reception.ReservationAsync(reservationId)).Version);
        var request = new ReserveAgainRequest(Hotels.A, reservationId, Guid.NewGuid(), version, Guid.CreateVersion7());

        // Act
        var response = await broken.Reception.ReserveAgainAsync(request);

        // Assert
        await response.ShouldBeRefusedAsync("room.not-available");
        await system.ShouldBeAsync(reservationId, "Pending", Stay);
        (await broken.Reception.ReservationsAsync()).Total.Should().Be(1);
        await (await broken.Reception.ConfirmAsync(reservationId)).ShouldBeOkAsync();
    }

    [Fact]
    public async Task ReserveAgain_RepeatedByUserWhoLostTheRight_Returns403WithoutTheResult()
    {
        // Arrange
        await using var system = await ServicesSystem.StartAsync(new(Users.All) { Mode = BookingRoleSources.ClaimsRoles });
        var request = (await system.RanOutAsync(await system.ARoomAsync(), Stay))[0];
        await (await system.Reservations(Users.ReceptionOfA).ReserveAgainAsync(request)).ShouldBeOkAsync();

        // Act
        var replay = await system.Reservations(new User(Users.ReceptionOfA.Name, null)).ReserveAgainAsync(request);

        // Assert
        replay.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await replay.Content.ReadAsStringAsync()).Should().NotContain("version");
    }
}
