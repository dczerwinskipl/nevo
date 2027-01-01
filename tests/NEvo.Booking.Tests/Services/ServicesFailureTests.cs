using System.Net.Http.Json;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using FluentAssertions;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NEvo.Booking.Availability.Contracts;
using NEvo.Booking.ServiceHosting;
using NEvo.Booking.Tests.Scenarios;
using static NEvo.Booking.Tests.Scenarios.FailureSteps;
using Status = NEvo.Messaging.EntityFramework.Models.OutboxMessage.OutboxMessageStatus;

namespace NEvo.Booking.Tests.Services;

/// <summary>What a failure does between services. <c>MonolithFailureTests</c> shows the same moments in one host.</summary>
public sealed class ServicesFailureTests
{
    private static readonly Days Latest = new(26, 30);

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(false, false)]
    public async Task Hold_AfterRollbackOnAnotherHost_RecoversOnlyTheCallersOwnDays(bool proposal, bool skipRelease)
    {
        await using var broken = await ServicesFailureSystem.StartAsync();
        var system = broken.System;
        var roomId = await system.ARoomAsync();
        var operationId = Guid.CreateVersion7();
        var url = proposal ? "/api/reservations/change-period" : "/api/reservations";
        var first = proposal ? await system.AConfirmedReservationAsync(roomId, Stay) : Guid.NewGuid();
        var second = proposal ? await system.AConfirmedReservationAsync(roomId, new Days(16, 18)) : Guid.NewGuid();
        var last = new Days(26, 30);
        async Task<object> Request(Guid reservationId, Days days) => new
        {
            operationId, reservationId, roomId, hotelId = Hotels.A, days.Start, days.End,
            version = proposal ? (await broken.Reception.ReservationAsync(reservationId)).Version : null
        };
        var a = await Request(first, Later);
        var b = await Request(second, last);
        broken.Commands.FailAfter = typeof(HoldRoom);
        broken.Commands.SkipRelease = true;
        (await broken.Reception.PostAsJsonAsync(url, a)).StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        broken.Commands.SkipRelease = skipRelease;
        (await system.Reservations(Users.ManagerOfA).PostAsJsonAsync(url, b)).StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        await system.ShouldBeTakenAsync(roomId, Later);
        if (skipRelease)
            await system.ShouldBeTakenAsync(roomId, last);
        else
            await system.ShouldBeFreeAsync(roomId, last);
        await using var next = system.AnotherReservationsHost();
        var reception = next.Client(system.Token(Module.Reservations, Users.ReceptionOfA));
        var manager = next.Client(system.Token(Module.Reservations, Users.ManagerOfA));
        // D-14: a failed try leaves no operation record; both callers retry their own operations, and reuse is refused only after an outcome.
        await (await manager.PostAsJsonAsync(url, b)).ShouldBeOkAsync();
        await (await reception.PostAsJsonAsync(url, a)).ShouldBeOkAsync();
        await (await reception.PostAsJsonAsync(url, b)).ShouldBeRefusedAsync("operation.reused");
        await system.ShouldBeTakenAsync(roomId, Later);
        await system.ShouldBeTakenAsync(roomId, last);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Reserve_RetriedWithSameOrDifferentDaysAfterLeftHold_HoldsAndConfirmsStoredDays(bool sameDays)
    {
        // Arrange
        await using var broken = await ServicesFailureSystem.StartAsync();
        var system = broken.System;
        var roomId = await system.ARoomAsync();
        var reservationId = Guid.NewGuid();
        var operationId = Guid.CreateVersion7();
        var targetDays = sameDays ? Stay : Later;
        (broken.Commands.FailAfter, broken.Commands.SkipRelease) = (typeof(HoldRoom), true);
        (await broken.Reception.PostAsJsonAsync("/api/reservations",
            new { reservationId, hotelId = Hotels.A, roomId, Stay.Start, Stay.End, operationId }))
            .StatusCode.Should().Be(HttpStatusCode.InternalServerError);

        (broken.Commands.FailAfter, broken.Commands.SkipRelease) = (null, false);

        // Act
        await (await broken.Reception.PostAsJsonAsync("/api/reservations",
            new { reservationId, hotelId = Hotels.A, roomId, targetDays.Start, targetDays.End, operationId }))
            .ShouldBeOkAsync();

        // Assert
        await system.ShouldBeAsync(reservationId, "Pending", targetDays);
        await system.ShouldBeTakenAsync(roomId, targetDays);
        await (await broken.Reception.ConfirmAsync(reservationId)).ShouldBeOkAsync();
        await system.ShouldBeAsync(reservationId, "Confirmed", targetDays);
        system.Clock.Advance(MoreThanTheTimeToConfirm);
        await system.ShouldBeTakenAsync(roomId, targetDays);
        if (!sameDays)
        {
            await system.ShouldBeFreeAsync(roomId, Stay);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ChangePeriod_RetriedWithSameOrDifferentDaysAfterLeftHold_HoldsAndConfirmsStoredDays(bool sameDays)
    {
        // Arrange
        await using var broken = await ServicesFailureSystem.StartAsync();
        var system = broken.System;
        var roomId = await system.ARoomAsync();
        var reservationId = await system.AConfirmedReservationAsync(roomId, Stay);
        var version = (await broken.Reception.ReservationAsync(reservationId)).Version;
        var operationId = Guid.CreateVersion7();
        var targetDays = sameDays ? Later : Latest;
        (broken.Commands.FailAfter, broken.Commands.SkipRelease) = (typeof(HoldRoom), true);
        (await broken.Reception.PostAsJsonAsync("/api/reservations/change-period",
            new { hotelId = Hotels.A, reservationId, Later.Start, Later.End, operationId, version }))
            .StatusCode.Should().Be(HttpStatusCode.InternalServerError);

        (broken.Commands.FailAfter, broken.Commands.SkipRelease) = (null, false);

        // Act
        await (await broken.Reception.PostAsJsonAsync("/api/reservations/change-period",
            new { hotelId = Hotels.A, reservationId, targetDays.Start, targetDays.End, operationId, version }))
            .ShouldBeOkAsync();

        // Assert
        await system.ShouldBeAsync(reservationId, "Confirmed", Stay, proposed: targetDays);
        await system.ShouldBeTakenAsync(roomId, targetDays);
        await (await broken.Reception.ConfirmAsync(reservationId)).ShouldBeOkAsync();
        await system.ShouldBeAsync(reservationId, "Confirmed", targetDays);
        await system.ShouldBecomeFreeAsync(roomId, Stay);
        system.Clock.Advance(MoreThanTheTimeToConfirm);
        await system.ShouldBeTakenAsync(roomId, targetDays);
        if (!sameDays)
        {
            await system.ShouldBeFreeAsync(roomId, Later);
        }
    }

    [Theory]
    [InlineData(false, true, false)]
    [InlineData(false, true, true)]
    [InlineData(false, false, false)]
    [InlineData(false, false, true)]
    [InlineData(true, true, false)]
    [InlineData(true, true, true)]
    [InlineData(true, false, false)]
    [InlineData(true, false, true)]
    public async Task Hold_LateMessagesFromFirstTryInEitherOrder_LeaveSecondTryConfirmable(bool proposal, bool sameDays, bool releaseFirst)
    {
        // Arrange
        await using var broken = await ServicesFailureSystem.StartAsync();
        var system = broken.System;
        var roomId = await system.ARoomAsync();
        var reservationId = proposal ? await system.AConfirmedReservationAsync(roomId, Stay) : Guid.NewGuid();
        var version = proposal ? (await broken.Reception.ReservationAsync(reservationId)).Version : null;
        var operationId = Guid.CreateVersion7();
        var url = proposal ? "/api/reservations/change-period" : "/api/reservations";
        var firstDays = proposal ? Later : Stay;
        var targetDays = sameDays ? firstDays : (proposal ? Latest : Later);
        var holdsBefore = broken.Network.SentOf(nameof(HoldRoom)).Count;
        (broken.Commands.FailAfter, broken.Commands.SkipRelease) = (typeof(HoldRoom), true);
        (await broken.Reception.PostAsJsonAsync(url,
            new { reservationId, hotelId = Hotels.A, roomId, firstDays.Start, firstDays.End, operationId, version }))
            .StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        var firstHoldEnvelope = broken.Network.SentOf(nameof(HoldRoom)).Skip(holdsBefore).First().Body;
        var firstHoldId = ExtractHoldId(firstHoldEnvelope);

        (broken.Commands.FailAfter, broken.Commands.SkipRelease) = (null, false);
        await (await broken.Reception.PostAsJsonAsync(url,
            new { reservationId, hotelId = Hotels.A, roomId, targetDays.Start, targetDays.End, operationId, version }))
            .ShouldBeOkAsync();

        var lateHold = WithFreshMessageId(firstHoldEnvelope);
        var lateRelease = ReleaseHoldEnvelope(firstHoldId);
        using var serviceClient = system.AvailabilityHost.Client(
            await system.Identity.ServiceTokenAsync("reservations", ExampleIdentityHost.ReservationsSecret));

        // Act
        var messages = releaseFirst ? new[] { lateRelease, lateHold } : new[] { lateHold, lateRelease };
        foreach (var body in messages)
        {
            using var content = new StringContent(body, Encoding.UTF8, "application/json");
            await (await serviceClient.PostAsync("/internal/messages/dispatch", content)).ShouldBeOkAsync();
        }

        // Assert
        await system.ShouldBeTakenAsync(roomId, targetDays);
        await (await broken.Reception.ConfirmAsync(reservationId)).ShouldBeOkAsync();
        await system.ShouldBeAsync(reservationId, "Confirmed", targetDays);
        system.Clock.Advance(MoreThanTheTimeToConfirm);
        await system.ShouldBeTakenAsync(roomId, targetDays);
        if (!sameDays)
        {
            await system.ShouldBeFreeAsync(roomId, firstDays);
        }
    }

    [Fact]
    public async Task Reserve_ErrorAfterTheHold_ReleasesItAndStoresNothing()
    {
        // Arrange
        await using var broken = await ServicesFailureSystem.StartAsync();
        var system = broken.System;
        var roomId = await system.ARoomAsync();
        broken.Commands.FailAfter = typeof(HoldRoom);

        // Act
        (await broken.Reception.ReserveAsync(Guid.NewGuid(), Hotels.A, roomId, Stay))
            .StatusCode.Should().Be(HttpStatusCode.InternalServerError);

        // Assert
        (await broken.Reception.ReservationsAsync()).Total.Should().Be(0);
        await system.ShouldBeFreeAsync(roomId, Stay);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ChangePeriod_ErrorAfterTheHold_ReleasesItAndKeepsTheReservation(bool confirmed)
    {
        // Arrange
        await using var broken = await ServicesFailureSystem.StartAsync();
        var system = broken.System;
        var roomId = await system.ARoomAsync();
        var reservationId = await broken.Reception.ReservedAsync(Hotels.A, roomId, Stay);
        if (confirmed)
        {
            await (await broken.Reception.ConfirmAsync(reservationId)).ShouldBeOkAsync();
        }

        broken.Commands.FailAfter = typeof(HoldRoom);

        // Act
        (await broken.Reception.ChangePeriodAsync(reservationId, Later)).StatusCode.Should().Be(HttpStatusCode.InternalServerError);

        // Assert
        await system.ShouldBeAsync(reservationId, confirmed ? "Confirmed" : "Pending", Stay);
        await system.ShouldBeTakenAsync(roomId, Stay);
        await system.ShouldBeFreeAsync(roomId, Later);
    }

    /// <summary>The crash: Reservations fails after the hold, and the release is skipped on purpose.</summary>
    [Fact]
    public async Task Reserve_CrashAfterTheHold_LeavesTheHoldUntilItsTimeIsOver()
    {
        // Arrange
        await using var broken = await ServicesFailureSystem.StartAsync();
        var system = broken.System;
        var roomId = await system.ARoomAsync();
        (broken.Commands.FailAfter, broken.Commands.SkipRelease) = (typeof(HoldRoom), true);

        // Act
        (await broken.Reception.ReserveAsync(Guid.NewGuid(), Hotels.A, roomId, Stay))
            .StatusCode.Should().Be(HttpStatusCode.InternalServerError);

        // Assert
        (await broken.Reception.ReservationsAsync()).Total.Should().Be(0);
        await system.ShouldBeTakenAsync(roomId, Stay);
        system.Clock.Advance(MoreThanTheTimeToConfirm);
        await system.ShouldBeFreeAsync(roomId, Stay);

        // Act & Assert
        broken.Commands.FailAfter = null;
        await broken.Reception.ReservedAsync(Hotels.A, roomId, Stay);
    }

    /// <summary>The crash: as above, while a period is changed.</summary>
    [Fact]
    public async Task ChangePeriod_CrashAfterTheHold_KeepsTheReservationAndItsClaim()
    {
        // Arrange
        await using var broken = await ServicesFailureSystem.StartAsync();
        var system = broken.System;
        var roomId = await system.ARoomAsync();
        var reservationId = await system.AConfirmedReservationAsync(roomId, Stay);
        (broken.Commands.FailAfter, broken.Commands.SkipRelease) = (typeof(HoldRoom), true);

        // Act
        (await broken.Reception.ChangePeriodAsync(reservationId, Later)).StatusCode.Should().Be(HttpStatusCode.InternalServerError);

        // Assert
        await system.ShouldBeAsync(reservationId, "Confirmed", Stay);
        await system.ShouldBeTakenAsync(roomId, Later);
        system.Clock.Advance(MoreThanTheTimeToConfirm);
        await system.ShouldBeFreeAsync(roomId, Later);
        await system.ShouldBeTakenAsync(roomId, Stay);
    }

    [Fact]
    public async Task Reserve_LostAnswerToTheHold_ReleasesItAndStoresNothing()
    {
        // Arrange
        await using var broken = await ServicesFailureSystem.StartAsync();
        var system = broken.System;
        var roomId = await system.ARoomAsync();
        broken.Network.Rule = type => type == nameof(HoldRoom) ? Answer.Lost : Answer.Arrives;

        // Act
        (await broken.Reception.ReserveAsync(Guid.NewGuid(), Hotels.A, roomId, Stay))
            .StatusCode.Should().Be(HttpStatusCode.InternalServerError);

        // Assert
        broken.Network.SentOf(nameof(HoldRoom)).Should().NotBeEmpty();
        (await broken.Reception.ReservationsAsync()).Total.Should().Be(0);
        await system.ShouldBeFreeAsync(roomId, Stay);
    }

    [Fact]
    public async Task Reservations_WhileAvailabilityIsStopped_StoreNothingNewAndFreeGivenUpDaysAfterTheRestart()
    {
        // Arrange
        await using var broken = await ServicesFailureSystem.StartAsync();
        var system = broken.System;
        var reception = broken.Reception;
        var cancelledRoom = await system.ARoomAsync("101");
        var withdrawnRoom = await system.ARoomAsync("102");
        var pendingRoom = await system.ARoomAsync("103");
        var cancelled = await system.AConfirmedReservationAsync(cancelledRoom, Stay);
        var withdrawn = await system.AConfirmedReservationAsync(withdrawnRoom, Stay);
        await (await reception.ChangePeriodAsync(withdrawn, Later)).ShouldBeOkAsync();
        var pending = await reception.ReservedAsync(Hotels.A, pendingRoom, Stay);
        await system.StopAvailabilityAsync();

        // Act & Assert
        foreach (var response in new[]
                 {
                     await reception.ReserveAsync(Guid.NewGuid(), Hotels.A, pendingRoom, Later),
                     await reception.ChangePeriodAsync(cancelled, Later),
                     await reception.ConfirmAsync(pending),
                     await reception.ConfirmAsync(withdrawn)
                 })
        {
            response.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        }

        (await reception.ReservationsAsync()).Total.Should().Be(3);
        await system.ShouldBeAsync(cancelled, "Confirmed", Stay);
        await system.ShouldBeAsync(pending, "Pending", Stay);
        await system.ShouldBeAsync(withdrawn, "Confirmed", Stay, proposed: Later);
        await (await reception.CancelAsync(cancelled)).ShouldBeOkAsync();
        await (await reception.WithdrawChangeAsync(withdrawn)).ShouldBeOkAsync();

        // Act
        system.StartAvailability();

        // Assert
        await system.ShouldBecomeFreeAsync(cancelledRoom, Stay, ARestart);
        await system.ShouldBecomeFreeAsync(withdrawnRoom, Later, ARestart);
        await system.ShouldBeTakenAsync(withdrawnRoom, Stay);
    }

    /// <summary>The HTTP client repeats the request by itself, inside the one call of the handler.</summary>
    [Fact]
    public async Task Confirm_OneLostAnswer_StillEndsInConfirmed()
    {
        // Arrange
        await using var broken = await ServicesFailureSystem.StartAsync();
        var system = broken.System;
        var reservationId = await broken.Reception.ReservedAsync(Hotels.A, await system.ARoomAsync(), Stay);
        var lost = 0;
        broken.Network.Rule = type => type == nameof(ConfirmClaim) && Interlocked.Increment(ref lost) == 1 ? Answer.Lost : Answer.Arrives;

        // Act
        await (await broken.Reception.ConfirmAsync(reservationId)).ShouldBeOkAsync();

        // Assert
        broken.Network.SentOf(nameof(ConfirmClaim)).Should().HaveCount(2);
        broken.Commands.Count<ConfirmClaim>().Should().Be(1);
        await system.ShouldBeAsync(reservationId, "Confirmed", Stay);
    }

    [Fact]
    public async Task Confirm_FirstCallWithoutAnAnswer_IsConfirmedByTheSecondWithTheSameMessage()
    {
        // Arrange
        await using var broken = await ServicesFailureSystem.StartAsync();
        var system = broken.System;
        var reservationId = await broken.Reception.ReservedAsync(Hotels.A, await system.ARoomAsync(), Stay);
        // Every answer of the first call of the handler is lost, its repetitions included.
        broken.Network.Rule = type => type == nameof(ConfirmClaim) && broken.Commands.Count<ConfirmClaim>() == 1
            ? Answer.Lost
            : Answer.Arrives;

        // Act
        await (await broken.Reception.ConfirmAsync(reservationId)).ShouldBeOkAsync();

        // Assert
        broken.Commands.Count<ConfirmClaim>().Should().Be(2);
        broken.Network.SentOf(nameof(ConfirmClaim)).Select(m => m.MessageId).Distinct().Should().ContainSingle();
        await system.ShouldBeAsync(reservationId, "Confirmed", Stay);
    }

    /// <summary>
    /// "lost": Availability confirms and no answer comes back. "crash": Reservations fails after the confirmation, before it
    /// commits. Either way Availability has a firm claim that Reservations does not know.
    /// </summary>
    [Theory]
    [InlineData("lost", "confirm")]
    [InlineData("lost", "cancel")]
    [InlineData("crash", "confirm")]
    [InlineData("crash", "cancel")]
    public async Task Confirm_NotLearnedByReservations_IsFoundAsOverdueAndSolved(string failure, string remedy)
    {
        // Arrange
        await using var broken = await ServicesFailureSystem.StartAsync();
        var system = broken.System;
        var roomId = await system.ARoomAsync();
        var reservationId = await broken.Reception.ReservedAsync(Hotels.A, roomId, Stay);
        Fail(broken, failure);

        // Act
        (await broken.Reception.ConfirmAsync(reservationId)).StatusCode.Should().Be(HttpStatusCode.InternalServerError);

        // Assert
        await system.ShouldBeAsync(reservationId, "Pending", Stay);
        system.Clock.Advance(MoreThanTheTimeToConfirm);
        await system.ShouldBeTakenAsync(roomId, Stay); // firm: a hold would have ended
        (await system.OverdueIdsAsync()).Should().Equal(reservationId);
        // The list shows the hotels of the user only.
        (await system.Reservations(Users.ReceptionOfB).OverdueAsync()).Total.Should().Be(0);

        // Act
        Repair(broken);
        if (remedy == "confirm")
        {
            await (await broken.Reception.ConfirmAsync(reservationId)).ShouldBeOkAsync();
            await system.ShouldBeAsync(reservationId, "Confirmed", Stay);
            await system.ShouldBeTakenAsync(roomId, Stay);
        }
        else
        {
            await (await broken.Reception.CancelAsync(reservationId)).ShouldBeOkAsync();
            await system.ShouldBecomeFreeAsync(roomId, Stay);
        }

        // Assert
        (await system.OverdueIdsAsync()).Should().BeEmpty();
    }

    [Theory]
    [InlineData("lost", "confirm")]
    [InlineData("lost", "withdraw")]
    [InlineData("crash", "confirm")]
    [InlineData("crash", "withdraw")]
    [InlineData("lost", "withdraw while Availability is stopped")]
    public async Task ConfirmChange_NotLearnedByReservations_KeepsStatusAndPeriodAndIsSolved(string failure, string remedy)
    {
        // Arrange
        await using var broken = await ServicesFailureSystem.StartAsync();
        var system = broken.System;
        var roomId = await system.ARoomAsync();
        var reservationId = await system.AConfirmedReservationAsync(roomId, Stay);
        await (await broken.Reception.ChangePeriodAsync(reservationId, Later)).ShouldBeOkAsync();
        Fail(broken, failure);

        // Act
        (await broken.Reception.ConfirmAsync(reservationId)).StatusCode.Should().Be(HttpStatusCode.InternalServerError);

        // Assert
        await system.ShouldBeAsync(reservationId, "Confirmed", Stay, proposed: Later);
        system.Clock.Advance(MoreThanTheTimeToConfirm);
        await system.ShouldBeTakenAsync(roomId, Stay);
        await system.ShouldBeTakenAsync(roomId, Later);
        (await system.OverdueIdsAsync()).Should().Equal(reservationId);

        // Act
        Repair(broken);
        if (remedy == "confirm")
        {
            await (await broken.Reception.ConfirmAsync(reservationId)).ShouldBeOkAsync();
            await system.ShouldBeAsync(reservationId, "Confirmed", Later);
            await system.ShouldBecomeFreeAsync(roomId, Stay);
            await system.ShouldBeTakenAsync(roomId, Later);
        }
        else
        {
            var stopped = remedy != "withdraw";
            if (stopped)
            {
                await system.StopAvailabilityAsync();
            }

            await (await broken.Reception.WithdrawChangeAsync(reservationId)).ShouldBeOkAsync();
            if (stopped)
            {
                system.StartAvailability();
            }

            await system.ShouldBeAsync(reservationId, "Confirmed", Stay);
            await system.ShouldBecomeFreeAsync(roomId, Later, ARestart); // the event deletes a firm claim too
            await system.ShouldBeTakenAsync(roomId, Stay);
        }

        // Assert
        (await system.OverdueIdsAsync()).Should().BeEmpty();
    }

    /// <summary>The time limit, measured with the resilience handler of ServiceDefaults in place.</summary>
    [Fact]
    public async Task Confirm_SlowAvailability_EndsEachCallAfterFiveSeconds()
    {
        // Arrange
        await using var broken = await ServicesFailureSystem.StartAsync();
        var system = broken.System;
        var roomId = await system.ARoomAsync();
        var reservationId = await broken.Reception.ReservedAsync(Hotels.A, roomId, Stay);
        broken.System.ReservationsSettings.ProductCallLimits = true;
        broken.Network.Rule = type => type == nameof(ConfirmClaim) ? Answer.Never : Answer.Arrives;

        // Act
        var watch = Stopwatch.StartNew();
        var response = await broken.Reception.ConfirmAsync(reservationId);
        watch.Stop();

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        // The token for Availability is kept from the reservation above. The upper bounds leave room for a loaded machine and
        // stay below those of the resilience handler, 10 seconds an attempt.
        broken.Commands.Durations<ConfirmClaim>().Should().HaveCount(2)
            .And.OnlyContain(took => took > TimeSpan.FromSeconds(4.5) && took < TimeSpan.FromSeconds(9.5));
        watch.Elapsed.Should().BeGreaterThan(TimeSpan.FromSeconds(9)).And.BeLessThan(TimeSpan.FromSeconds(19));
        await system.ShouldBeAsync(reservationId, "Pending", Stay);
    }

    [Theory]
    [InlineData("Down")]
    [InlineData("Slow")]
    public async Task IdentityHost_StoppedWithATokenKept_ChangesNothingBetweenServices(string identity)
    {
        // Arrange
        await using var broken = await ServicesFailureSystem.StartAsync();
        var system = broken.System;
        var reception = broken.Reception;
        var roomId = await system.ARoomAsync();
        // The setup gets the tokens of Reservations for Availability and RoomManagement.
        var confirmed = await system.AConfirmedReservationAsync(roomId, Stay);
        (await reception.ReservationsAsync()).Items.Should().OnlyContain(r => r.RoomName != null);
        system.ReservationsSettings.ProductTokenLimit = true;
        broken.Identity.Now = Enum.Parse<IdentityConnection.State>(identity);

        // Act
        var pending = await reception.ReservedAsync(Hotels.A, roomId, Later);
        await (await reception.ConfirmAsync(pending)).ShouldBeOkAsync();
        await (await reception.ChangePeriodAsync(confirmed, new(26, 30))).ShouldBeOkAsync();
        await (await reception.ConfirmAsync(confirmed)).ShouldBeOkAsync();

        // Assert
        (await reception.ReservationsAsync()).Items.Should().OnlyContain(r => r.RoomName != null);
        await system.ShouldBecomeFreeAsync(roomId, Stay, ARestart); // the event of the given up days arrives
    }

    [Theory]
    [InlineData("Down")]
    [InlineData("Slow")]
    public async Task IdentityHost_UnavailableWithoutAToken_StoresNothingThatAsksAndEventsWait(string identity)
    {
        // Arrange
        await using var broken = await ServicesFailureSystem.StartAsync();
        var system = broken.System;
        var reception = broken.Reception;
        var cancelledRoom = await system.ARoomAsync("101");
        var withdrawnRoom = await system.ARoomAsync("102");
        var cancelled = await system.AConfirmedReservationAsync(cancelledRoom, Stay);
        var withdrawn = await system.AConfirmedReservationAsync(withdrawnRoom, Stay);
        await (await reception.ChangePeriodAsync(withdrawn, Later)).ShouldBeOkAsync();
        var pending = await reception.ReservedAsync(Hotels.A, cancelledRoom, Later);
        // A restart, so that Reservations has no token.
        await system.RestartReservationsAsync();
        reception = broken.Reception;
        system.ReservationsSettings.ProductTokenLimit = true;
        broken.Identity.Now = Enum.Parse<IdentityConnection.State>(identity);
        // The first request of a host is slow by itself, and the calls below are timed.
        await reception.ReservationsAsync();

        // Act & Assert
        foreach (var send in new Func<Task<HttpResponseMessage>>[]
                 {
                     () => reception.ReserveAsync(Guid.NewGuid(), Hotels.A, withdrawnRoom, new(26, 30)),
                     () => reception.ChangePeriodAsync(cancelled, new(26, 30)),
                     () => reception.ConfirmAsync(pending)
                 })
        {
            var watch = Stopwatch.StartNew();
            (await send()).StatusCode.Should().Be(HttpStatusCode.InternalServerError);
            // At most 2 seconds for each of the two messages: the hold and its release, or a confirmation and its second try.
            watch.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(7));
        }

        (await reception.ReservationsAsync()).Total.Should().Be(3);
        await system.ShouldBeAsync(pending, "Pending", Later);

        // Act & Assert
        await (await reception.CancelAsync(cancelled)).ShouldBeOkAsync();
        await (await reception.WithdrawChangeAsync(withdrawn)).ShouldBeOkAsync();
        // RoomManagement is asked for the names with a token too.
        (await reception.ReservationsAsync()).Items.Should().OnlyContain(r => r.RoomName == null);
        await Eventually.HoldsAsync(async () =>
            (await OutboxAsync(system)).Should().HaveCount(2).And.Contain(row => row.Deferrals > 0));
        (await OutboxAsync(system)).Should().OnlyContain(row => row.Attempts == 0 && row.Status != Status.Published);
        await system.ShouldBeTakenAsync(cancelledRoom, Stay);

        // Act
        system.ReservationsSettings.ProductTokenLimit = false;
        broken.Identity.Now = IdentityConnection.State.Up;

        // Assert
        await system.ShouldBecomeFreeAsync(cancelledRoom, Stay, ARestart);
        await system.ShouldBecomeFreeAsync(withdrawnRoom, Later, ARestart);
    }

    /// <summary>The list asks RoomManagement for names only, so it must not wait long for them.</summary>
    [Fact]
    public async Task ReservationList_SilentRoomManagement_IsNotHeldUp()
    {
        // Arrange
        // Accepts the connection and never answers.
        using var silent = new TcpListener(IPAddress.Loopback, 0);
        silent.Start();
        await using var broken = await ServicesFailureSystem.StartAsync(settings =>
            settings.Values["ServiceCalls:Addresses:rooms"] = $"http://127.0.0.1:{((IPEndPoint)silent.LocalEndpoint).Port}");
        var roomId = await broken.System.ARoomAsync();
        await broken.Reception.ReservedAsync(Hotels.A, roomId, Stay);
        broken.System.ReservationsSettings.ProductCallLimits = true;

        // Act
        var watch = Stopwatch.StartNew();
        var list = await broken.Reception.ReservationsAsync();
        watch.Stop();

        // Assert
        list.Items.Should().ContainSingle().Which.RoomName.Should().BeNull();
        watch.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(8)); // the token and the 2 seconds of the names
    }

    [Fact]
    public async Task Outbox_MissingTable_FailsPublishingRequestsAndDeliversLater()
    {
        // Arrange
        await using var broken = await ServicesFailureSystem.StartAsync();
        var system = broken.System;
        var roomId = await system.ARoomAsync();
        var first = await system.AConfirmedReservationAsync(roomId, Stay);
        var second = await system.AConfirmedReservationAsync(roomId, Later);
        // The first event is stored while its receiver is stopped, so that it is still there when the table is back.
        await system.StopAvailabilityAsync();
        await (await broken.Reception.CancelAsync(first)).ShouldBeOkAsync();
        await TakeOutboxAwayWhenNothingIsSentAsync(system);
        system.StartAvailability();

        // Act
        (await broken.Reception.CancelAsync(second)).StatusCode.Should().Be(HttpStatusCode.InternalServerError);

        // Assert
        await system.ShouldBeAsync(second, "Confirmed", Later);
        await Task.Delay(TimeSpan.FromSeconds(2)); // the worker meets the missing table many times
        await (await system.Reservations(null).GetAsync("/health")).ShouldBeOkAsync();
        await system.ShouldBeTakenAsync(roomId, Stay);

        // Act
        await RenameAsync(system, "OutboxAway", "OutboxMessages");

        // Assert
        await system.ShouldBecomeFreeAsync(roomId, Stay, ARestart);
    }

    /// <summary>The database of the service cannot be reached when it starts.</summary>
    [Fact]
    public async Task Service_WithoutItsDatabase_DoesNotStart()
    {
        // Arrange
        var start = () => ServicesFailureSystem.StartAsync(settings =>
        {
            settings.Sqlite = null;
            settings.Values["ConnectionStrings:BookingSql"] =
                "Server=tcp:127.0.0.1,1;Database=none;User Id=none;Password=none;Connect Timeout=1;ConnectRetryCount=0";
        });

        // Act & Assert
        await start.Should().ThrowAsync<SqlException>();
    }

    private static void Fail(ServicesFailureSystem broken, string failure)
    {
        if (failure == "crash")
        {
            broken.Commands.FailAfter = typeof(ConfirmClaim);
        }
        else
        {
            broken.Network.Rule = type => type == nameof(ConfirmClaim) ? Answer.Lost : Answer.Arrives;
        }
    }

    private static void Repair(ServicesFailureSystem broken) => (broken.Commands.FailAfter, broken.Network.Rule) = (null, null);

    private static async Task<List<NEvo.Messaging.EntityFramework.Models.OutboxMessage>> OutboxAsync(ServicesSystem system)
    {
        await using var scope = system.ReservationsHost.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<MessagingDbContext>().OutboxMessages.AsNoTracking().ToListAsync();
    }

    /// <summary>
    /// A delivery that is under way while the table disappears could still reach the restarted Availability. A row is leased for
    /// as long as it is sent, and the transaction holds the write lock of the database: with no leased row in it, nothing is
    /// under way, and no row can be taken before the table is gone.
    /// </summary>
    private static Task TakeOutboxAwayWhenNothingIsSentAsync(ServicesSystem system) => Eventually.HoldsAsync(async () =>
    {
        await using var scope = system.ReservationsHost.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<MessagingDbContext>();
        await using var transaction = await db.Database.BeginTransactionAsync();
        (await db.OutboxMessages.CountAsync(row => row.LeasedUntil != null)).Should().Be(0, "a leased row is being sent");
        await db.Database.ExecuteSqlRawAsync("ALTER TABLE OutboxMessages RENAME TO OutboxAway");
        await transaction.CommitAsync();
    });

    private static async Task RenameAsync(ServicesSystem system, string table, string to)
    {
        await using var scope = system.ReservationsHost.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<MessagingDbContext>().Database;
#pragma warning disable EF1002 // the names are written in this file
        await database.ExecuteSqlRawAsync($"ALTER TABLE {table} RENAME TO {to}");
#pragma warning restore EF1002
    }

    private static Guid ExtractHoldId(string envelopeJson)
    {
        using var envelope = JsonDocument.Parse(envelopeJson);
        using var payload = JsonDocument.Parse(envelope.RootElement.GetProperty("Payload").GetString()!);
        return payload.RootElement.GetProperty("HoldId").GetGuid();
    }

    private static string WithFreshMessageId(string envelopeJson)
    {
        var node = JsonNode.Parse(envelopeJson)!.AsObject();
        node["MessageId"] = Guid.NewGuid().ToString();
        return node.ToJsonString();
    }

    private static string ReleaseHoldEnvelope(Guid holdId) => JsonSerializer.Serialize(new
    {
        MessageId = Guid.NewGuid(),
        MessageType = typeof(ReleaseHold).AssemblyQualifiedName,
        Payload = JsonSerializer.Serialize(new ReleaseHold(holdId)),
        Headers = new Dictionary<string, string>()
    });

    [Fact]
    public async Task Cancel_StaleVersion_IsJudgedOnceWithoutHiddenRetry()
    {
        // Arrange
        var loads = new ReservationLoadCounter();
        await using var system = await ServicesSystem.StartAsync(new(Users.All)
        {
            ConfigureReservations = settings => settings.Interceptors = [loads]
        });
        var reception = system.Reservations(Users.ReceptionOfA);
        var roomId = await system.ARoomAsync();
        var reservationId = await reception.ReservedAsync(Hotels.A, roomId, Stay);
        var staleVersion = Guid.NewGuid();
        var operationId = Guid.CreateVersion7();
        loads.Armed = true;

        // Act
        var response = await reception.PostAsJsonAsync("/api/reservations/cancel",
            new { hotelId = Hotels.A, reservationId, version = staleVersion, operationId });

        // Assert
        await response.ShouldBeRefusedAsync("concurrency-conflict");
        loads.Count.Should().Be(1, "T43: an outdated version is final and must never be retried by the host");
    }

    [Fact]
    public async Task Reserve_ExhaustedConcurrencyRetries_Returns503TryAgainWithoutRecordingAndAllowsRetry()
    {
        // Arrange
        var conflict = new AlwaysConcurrencyConflict();
        await using var system = await ServicesSystem.StartAsync(new(Users.All)
        {
            ConfigureReservations = settings => settings.Interceptors = [conflict]
        });
        var reception = system.Reservations(Users.ReceptionOfA);
        var roomId = await system.ARoomAsync();
        var reservationId = Guid.NewGuid();
        var operationId = Guid.CreateVersion7();
        var body = new { reservationId, hotelId = Hotels.A, roomId, Stay.Start, Stay.End, operationId };
        conflict.Armed = true;

        // Act
        var exhausted = await reception.PostAsJsonAsync("/api/reservations", body);

        // Assert
        exhausted.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        (await exhausted.Content.ReadAsStringAsync()).Should().Contain("operation.try-again");
        conflict.Attempts.Should().Be(4, "1 initial try plus 3 host retries");
        await using (var scope = system.ReservationsHost.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<NEvo.Booking.Hosting.OperationsDbContext>();
            (await db.Operations.CountAsync(x => EF.Property<Guid>(x, "OperationId") == operationId)).Should().Be(0);
        }

        // Act: once the store race clears, retrying the exact same OperationId succeeds.
        conflict.Armed = false;
        await (await reception.PostAsJsonAsync("/api/reservations", body)).ShouldBeOkAsync();
    }

    [Fact]
    public async Task Operations_SameUserLosingRightAfterCompletion_Returns403WithoutLeakingReplay()
    {
        // Arrange
        await using var system = await ServicesSystem.StartAsync(new(Users.All) { Mode = BookingRoleSources.ClaimsRoles });
        var reception = system.Reservations(Users.ReceptionOfA);
        var roomId = await system.ARoomAsync();
        var reservationId = Guid.NewGuid();
        var operationId = Guid.CreateVersion7();
        var body = new { reservationId, hotelId = Hotels.A, roomId, Stay.Start, Stay.End, operationId };
        await (await reception.PostAsJsonAsync("/api/reservations", body)).ShouldBeOkAsync();

        // Act: same user identity, now with a token carrying no hotel A role.
        var revokedUser = new User(Users.ReceptionOfA.Name, null);
        var replay = await system.Reservations(revokedUser).PostAsJsonAsync("/api/reservations", body);

        // Assert
        replay.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await replay.Content.ReadAsStringAsync()).Should().NotContain("replayed").And.NotContain("version");
    }

    private sealed class ReservationLoadCounter : Microsoft.EntityFrameworkCore.Diagnostics.DbCommandInterceptor
    {
        public bool Armed { get; set; }
        public int Count { get; private set; }

        public override ValueTask<Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<System.Data.Common.DbDataReader>> ReaderExecutingAsync(
            System.Data.Common.DbCommand command,
            Microsoft.EntityFrameworkCore.Diagnostics.CommandEventData eventData,
            Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<System.Data.Common.DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            if (Armed && eventData.Context is NEvo.Booking.Reservations.ReservationsDbContext && command.CommandText.Contains("SELECT"))
            {
                Count++;
            }

            return ValueTask.FromResult(result);
        }
    }

    private sealed class AlwaysConcurrencyConflict : Microsoft.EntityFrameworkCore.Diagnostics.SaveChangesInterceptor
    {
        public bool Armed { get; set; }
        public int Attempts { get; private set; }

        public override ValueTask<Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int>> SavingChangesAsync(
            Microsoft.EntityFrameworkCore.Diagnostics.DbContextEventData eventData,
            Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            if (Armed && eventData.Context is NEvo.Booking.Reservations.ReservationsDbContext)
            {
                Attempts++;
                throw new DbUpdateConcurrencyException("Simulated persistent store race.");
            }

            return ValueTask.FromResult(result);
        }
    }
}
