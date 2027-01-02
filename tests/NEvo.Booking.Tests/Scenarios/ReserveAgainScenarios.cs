using System.Net;
using System.Net.Http.Json;
using FluentAssertions;

namespace NEvo.Booking.Tests.Scenarios;

/// <summary>"Reserve again": one command that makes the new reservation and cancels the former one.</summary>
public abstract partial class ReservationScenarios
{
    private const string ReserveAgainPath = "/reserve-again";

    private sealed record FormerReservation(Guid RoomId, Guid ReservationId, Guid Version);

    /// <summary>A reservation whose time to confirm is over.</summary>
    private async Task<FormerReservation> AReservationThatRanOutAsync()
    {
        var roomId = await _system.ARoomAsync();
        var reservationId = await AReservationAsync(roomId, confirmed: false);
        _system.Clock.Advance(MoreThanTheTimeToConfirm);
        return new(roomId, reservationId, Guid.Parse((await ReadAsync(reservationId)).Version));
    }

    private Task<HttpResponseMessage> SendReserveAgainAsync(
        FormerReservation former, Guid newReservationId, Guid operationId, Guid? version = null) =>
        Reception.PostAsJsonAsync("/api/reservations" + ReserveAgainPath,
            new { hotelId = Hotels.A, former.ReservationId, newReservationId, version = version ?? former.Version, operationId });

    private async Task<int> CountReservationsAsync() => (await Reception.ReservationsAsync("?take=100")).Total;

    [Fact]
    public async Task ReserveAgain_ReservationThatRanOut_MakesTheNewOneAndCancelsTheFormer()
    {
        // Arrange
        var former = await AReservationThatRanOutAsync();
        var newReservationId = Guid.NewGuid();

        // Act
        var response = await SendReserveAgainAsync(former, newReservationId, Guid.CreateVersion7());

        // Assert
        await response.ShouldBeOkAsync();
        var made = await ReadAsync(newReservationId);
        (await response.Content.ReadFromJsonAsync<SavedAnswer>())!.Version.ToString().Should().Be(made.Version);
        (made.Status, made.RoomId, made.Start, made.End).Should().Be(("Pending", former.RoomId, Stay.Start, Stay.End));
        (await ReadAsync(former.ReservationId)).Status.Should().Be("Cancelled");
        await ShouldBeTakenAsync(former.RoomId, Stay);
    }

    [Fact]
    public async Task ReserveAgain_ReservationThatRanOut_GivesTheNewOneAFullTimeToConfirm()
    {
        // Arrange
        var former = await AReservationThatRanOutAsync();
        var newReservationId = Guid.NewGuid();
        var pressedAt = _system.Clock.GetUtcNow();

        // Act
        await (await SendReserveAgainAsync(former, newReservationId, Guid.CreateVersion7())).ShouldBeOkAsync();

        // Assert
        (await ReadAsync(newReservationId)).ConfirmBy.Should().BeCloseTo(pressedAt.AddMinutes(15), TimeSpan.FromSeconds(30));
    }

    [Fact]
    public async Task ReserveAgain_RepeatedAfterLostAnswerAndCancelledNewOne_AnswersAsDoneAndMakesNoThird()
    {
        // Arrange: the command is done, its answer is not read, and a colleague cancels the new reservation.
        var former = await AReservationThatRanOutAsync();
        var newReservationId = Guid.NewGuid();
        var operationId = Guid.CreateVersion7();
        var lost = await SendReserveAgainAsync(former, newReservationId, operationId);
        await lost.ShouldBeOkAsync();
        var lostBytes = await lost.Content.ReadAsByteArrayAsync();
        await (await Reception.CancelAsync(newReservationId)).ShouldBeOkAsync();

        // Act
        var repeated = await SendReserveAgainAsync(former, newReservationId, operationId);

        // Assert
        await repeated.ShouldBeOkAsync();
        (await repeated.Content.ReadAsByteArrayAsync()).Should().Equal(lostBytes);
        (await ReadAsync(newReservationId)).Status.Should().Be("Cancelled");
        (await CountReservationsAsync()).Should().Be(2);
    }

    [Fact]
    public async Task ReserveAgain_FormerHoldStillValid_RefusesAsRoomNotAvailableAndExtendsNothing()
    {
        // Arrange
        var roomId = await _system.ARoomAsync();
        var reservationId = await AReservationAsync(roomId, confirmed: false);
        var before = await ReadAsync(reservationId);
        var former = new FormerReservation(roomId, reservationId, Guid.Parse(before.Version));

        // Act
        var response = await SendReserveAgainAsync(former, Guid.NewGuid(), Guid.CreateVersion7());

        // Assert
        await response.ShouldBeRefusedAsync("room.not-available");
        (await ReadAsync(reservationId)).Should().Be(before);
        (await CountReservationsAsync()).Should().Be(1);
    }

    [Theory]
    [InlineData("confirmed")]
    [InlineData("proposal")]
    [InlineData("cancelled")]
    public async Task ReserveAgain_ReservationThatDoesNotWait_RefusesAsNotWaiting(string state)
    {
        // Arrange
        var roomId = await _system.ARoomAsync();
        var reservationId = await AReservationAsync(roomId, confirmed: state == "confirmed");
        if (state == "proposal")
        {
            await (await Reception.ChangePeriodAsync(reservationId, Later)).ShouldBeOkAsync();
        }
        else if (state == "cancelled")
        {
            await (await Reception.CancelAsync(reservationId)).ShouldBeOkAsync();
        }

        var former = new FormerReservation(roomId, reservationId, Guid.Parse((await ReadAsync(reservationId)).Version));

        // Act
        var response = await SendReserveAgainAsync(former, Guid.NewGuid(), Guid.CreateVersion7());

        // Assert
        await response.ShouldBeRefusedAsync("reservation.not-waiting");
        (await CountReservationsAsync()).Should().Be(1);
    }

    [Fact]
    public async Task ReserveAgain_FirstDayPassed_RefusesAsPeriodNotInFuture()
    {
        // Arrange
        var former = await AReservationThatRanOutAsync();
        var firstDay = new DateTimeOffset(Stay.Start.ToDateTime(new TimeOnly(12, 0)), TimeSpan.Zero);
        _system.Clock.Advance(firstDay - _system.Clock.GetUtcNow());

        // Act
        var response = await SendReserveAgainAsync(former, Guid.NewGuid(), Guid.CreateVersion7(_system.Clock.GetUtcNow()));

        // Assert
        await response.ShouldBeRefusedAsync("reservation.period-not-in-future");
        (await ReadAsync(former.ReservationId)).Status.Should().Be("Pending");
        (await CountReservationsAsync()).Should().Be(1);
    }

    [Fact]
    public async Task ReserveAgain_NewIdAlreadyUsed_RefusesAsAlreadyMadeAndKeepsTheFormer()
    {
        // Arrange
        var former = await AReservationThatRanOutAsync();
        var other = await Reception.ReservedAsync(Hotels.A, await _system.ARoomAsync("102"), Later);

        // Act
        var response = await SendReserveAgainAsync(former, other, Guid.CreateVersion7());

        // Assert
        await response.ShouldBeRefusedAsync("reservation.already-made");
        (await ReadAsync(former.ReservationId)).Status.Should().Be("Pending");
        (await ReadAsync(other)).Start.Should().Be(Later.Start);
    }

    [Theory]
    [InlineData("taken")]
    [InlineData("outOfUse")]
    public async Task ReserveAgain_RoomNotFree_RefusesAndChangesNothing(string why)
    {
        // Arrange
        var former = await AReservationThatRanOutAsync();
        if (why == "taken")
        {
            await AReservationAsync(former.RoomId, confirmed: true);
        }
        else
        {
            var manager = _system.RoomManagement(Users.ManagerOfA);
            await (await manager.DeactivateAsync(former.RoomId)).ShouldBeOkAsync();
            await Eventually.HoldsAsync(async () =>
                (await _system.Availability(Users.ManagerOfA).FreeRoomsAsync(Later)).Should().NotContain(former.RoomId));
        }

        var count = await CountReservationsAsync();
        var newReservationId = Guid.NewGuid();

        // Act
        var response = await SendReserveAgainAsync(former, newReservationId, Guid.CreateVersion7());

        // Assert
        await response.ShouldBeRefusedAsync("room.not-available");
        (await ReadAsync(former.ReservationId)).Status.Should().Be("Pending");
        (await CountReservationsAsync()).Should().Be(count);
    }

    [Fact]
    public async Task ReserveAgain_IdentityTooOld_RefusesAsExpiredAlsoAfterCleanup()
    {
        // Arrange
        var former = await AReservationThatRanOutAsync();
        var newReservationId = Guid.NewGuid();
        var operationId = Guid.CreateVersion7(_system.Clock.GetUtcNow());
        await (await SendReserveAgainAsync(former, newReservationId, operationId)).ShouldBeOkAsync();
        _system.Clock.Advance(TimeSpan.FromDays(7) + TimeSpan.FromHours(2));
        await RunOperationCleanupAsync();

        // Act
        var response = await SendReserveAgainAsync(former, newReservationId, operationId);

        // Assert
        await response.ShouldBeRefusedAsync("operation.expired");
        (await CountReservationsAsync()).Should().Be(2);
    }
}
