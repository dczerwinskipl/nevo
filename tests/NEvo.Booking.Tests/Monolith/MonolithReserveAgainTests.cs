using System.Net;
using FluentAssertions;
using NEvo.Booking.Availability.Contracts;
using NEvo.Booking.Tests.Scenarios;
using static NEvo.Booking.Tests.Scenarios.FailureSteps;

namespace NEvo.Booking.Tests.Monolith;

/// <summary>
/// The failure table of "Reserve again" in one host, where the modules share a transaction. A stopped Availability and a lost
/// answer cannot happen here.
/// </summary>
public sealed class MonolithReserveAgainTests
{
    private readonly DispatchProbe _commands = new();
    private readonly FailBeforeCommit _commit = new();

    private MonolithSystem Start() => new(Users.All, null, _commands.Use, _commit);

    [Theory]
    [InlineData("error")]
    [InlineData("crash")]
    [InlineData("commit")]
    public async Task ReserveAgain_FailureAfterTheHold_RollsEverythingBack(string failure)
    {
        // Arrange
        await using var system = Start();
        var reception = system.Reservations(Users.ReceptionOfA);
        var roomId = await system.ARoomAsync();
        var request = (await system.RanOutAsync(roomId, Stay))[0];
        (_commands.FailAfter, _commands.SkipRelease) = (failure == "commit" ? null : typeof(HoldRoom), failure == "crash");
        _commit.Armed = failure == "commit";

        // Act
        var response = await reception.ReserveAgainAsync(request);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        (await reception.ReservationsAsync()).Total.Should().Be(1);
        await system.ShouldBeAsync(request.ReservationId, "Pending", Stay);
        await system.ShouldBeFreeAsync(roomId, Stay);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ReserveAgain_RetriedAfterRollback_HoldsAndConfirmsStoredDays(bool sameContents)
    {
        // Arrange
        await using var system = Start();
        var reception = system.Reservations(Users.ReceptionOfA);
        var roomId = await system.ARoomAsync();
        var requests = await system.RanOutAsync(roomId, Stay, Later);
        var first = requests[0];
        var second = sameContents ? first : requests[1] with { OperationId = first.OperationId };
        var days = sameContents ? Stay : Later;
        (_commands.FailAfter, _commands.SkipRelease) = (typeof(HoldRoom), true);
        (await reception.ReserveAgainAsync(first)).StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        (_commands.FailAfter, _commands.SkipRelease) = (null, false);

        // Act
        await (await reception.ReserveAgainAsync(second)).ShouldBeOkAsync();

        // Assert
        await system.ShouldBeAsync(second.NewReservationId, "Pending", days);
        await system.ShouldBeAsync(second.ReservationId, "Cancelled", days);
        await (await reception.ConfirmAsync(second.NewReservationId)).ShouldBeOkAsync();
        system.Clock.Advance(MoreThanTheTimeToConfirm);
        await system.ShouldBeTakenAsync(roomId, days);
        if (!sameContents)
        {
            await system.ShouldBeFreeAsync(roomId, Stay);
        }
    }
}
