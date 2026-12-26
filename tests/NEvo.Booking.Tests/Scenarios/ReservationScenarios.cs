using System.Net;
using FluentAssertions;

namespace NEvo.Booking.Tests.Scenarios;

/// <summary>The scenarios of Reservations. Each setup of the system derives a class and starts the system.</summary>
public abstract class ReservationScenarios : IAsyncLifetime
{
    private static readonly Days Stay = new(10, 15);
    private static readonly Days Later = new(20, 25);
    private static readonly Days Latest = new(26, 30);
    private static readonly TimeSpan MoreThanTheTimeToConfirm = TimeSpan.FromMinutes(16);

    private IBookingSystem _system = default!;

    protected abstract Task<IBookingSystem> StartAsync(IReadOnlyList<User> users);

    public async Task InitializeAsync() => _system = await StartAsync(Users.All);

    public async Task DisposeAsync() => await _system.DisposeAsync();

    private HttpClient Reception => _system.Reservations(Users.ReceptionOfA);

    /// <summary>A room that Availability has heard of.</summary>
    private async Task<Guid> ARoomAsync(Guid? hotelId = null, string name = "101")
    {
        var hotel = hotelId ?? Hotels.A;
        var manager = hotel == Hotels.A ? Users.ManagerOfA : Users.ManagerOfB;
        var roomId = await _system.RoomManagement(manager).RegisteredAsync(hotel, name);
        await Eventually.HoldsAsync(async () =>
            (await _system.Availability(manager).FreeRoomsAsync(Stay)).Should().Contain(roomId));
        return roomId;
    }

    /// <summary>A hold takes effect at once in both setups.</summary>
    private async Task ShouldBeTakenAsync(Guid roomId, params Days[] periods)
    {
        foreach (var days in periods)
        {
            (await _system.Availability(Users.ReceptionOfA).FreeRoomsAsync(days)).Should().NotContain(roomId, $"{days} is taken");
        }
    }

    /// <summary>What is given up is free a moment later between services.</summary>
    private async Task ShouldBecomeFreeAsync(Guid roomId, params Days[] periods)
    {
        foreach (var days in periods)
        {
            await Eventually.HoldsAsync(async () =>
                (await _system.Availability(Users.ReceptionOfA).FreeRoomsAsync(days)).Should().Contain(roomId, $"{days} is free"));
        }
    }

    private async Task<ReservationView> ReadAsync(Guid reservationId) =>
        (await Reception.ReservationsAsync("?take=100")).Items.Single(r => r.ReservationId == reservationId);

    private async Task ShouldBeAsync(Guid reservationId, string status, Days days, Days? proposed = null)
    {
        var reservation = await ReadAsync(reservationId);
        (reservation.Status, reservation.Start, reservation.End).Should().Be((status, days.Start, days.End));
        (reservation.Proposal?.Start, reservation.Proposal?.End).Should().Be((proposed?.Start, proposed?.End));
    }

    private async Task<Guid> AReservationAsync(Guid roomId, bool confirmed, Days? days = null)
    {
        var reservationId = await Reception.ReservedAsync(Hotels.A, roomId, days ?? Stay);
        if (confirmed)
        {
            await (await Reception.ConfirmAsync(reservationId)).ShouldBeOkAsync();
        }

        return reservationId;
    }

    private static string StatusOf(bool confirmed) => confirmed ? "Confirmed" : "Pending";

    [Fact]
    public async Task ARoom_IsReserved_Confirmed_AndCancelled()
    {
        var roomId = await ARoomAsync();

        var reservationId = await Reception.ReservedAsync(Hotels.A, roomId, Stay);

        var pending = await ReadAsync(reservationId);
        (pending.HotelId, pending.RoomId, pending.RoomName, pending.Status).Should().Be((Hotels.A, roomId, "101", "Pending"));
        pending.ConfirmBy.Should().BeCloseTo(DateTimeOffset.UtcNow.AddMinutes(15), TimeSpan.FromMinutes(1));
        await ShouldBeTakenAsync(roomId, Stay);

        await (await Reception.ConfirmAsync(reservationId)).ShouldBeOkAsync();
        await (await Reception.ConfirmAsync(reservationId)).ShouldBeOkAsync();
        await ShouldBeAsync(reservationId, "Confirmed", Stay);
        (await ReadAsync(reservationId)).ConfirmBy.Should().BeNull();

        await (await Reception.CancelAsync(reservationId)).ShouldBeOkAsync();
        await ShouldBeAsync(reservationId, "Cancelled", Stay);
        await ShouldBecomeFreeAsync(roomId, Stay);
        await Reception.ReservedAsync(Hotels.A, roomId, Stay);
    }

    [Fact]
    public async Task ACancelledReservation_CannotChange()
    {
        var roomId = await ARoomAsync();
        var reservationId = await AReservationAsync(roomId, confirmed: false);
        await (await Reception.CancelAsync(reservationId)).ShouldBeOkAsync();

        foreach (var response in new[]
                 {
                     await Reception.ConfirmAsync(reservationId),
                     await Reception.CancelAsync(reservationId),
                     await Reception.ChangePeriodAsync(reservationId, Later),
                     await Reception.WithdrawChangeAsync(reservationId)
                 })
        {
            await response.ShouldBeRefusedAsync("reservation.cancelled");
        }
    }

    [Fact]
    public async Task ATakenRoom_OneInMaintenance_OrAnUnknownOne_IsRefused_AndNothingIsStored()
    {
        var roomId = await ARoomAsync();
        var roomOfB = await ARoomAsync(Hotels.B, "201");
        await AReservationAsync(roomId, confirmed: false);
        var planner = _system.Availability(Users.PlannerOfA);
        await planner.PlannedAsync(roomId, Later);

        await (await Reception.ReserveAsync(Guid.NewGuid(), Hotels.A, roomId, new(14, 18))).ShouldBeRefusedAsync("room.not-available");
        await (await Reception.ReserveAsync(Guid.NewGuid(), Hotels.A, roomId, new(18, 22))).ShouldBeRefusedAsync("room.not-available");
        await (await planner.PlanAsync(Guid.NewGuid(), roomId, new(12, 18))).ShouldBeRefusedAsync("room.not-available");
        await (await Reception.ReserveAsync(Guid.NewGuid(), Hotels.A, Guid.NewGuid(), Stay)).ShouldBeRefusedAsync("room.unknown");
        // A room of another hotel cannot be reserved through one's own.
        await (await Reception.ReserveAsync(Guid.NewGuid(), Hotels.A, roomOfB, Stay)).ShouldBeRefusedAsync("room.unknown");

        (await Reception.ReservationsAsync()).Total.Should().Be(1);
    }

    [Fact]
    public async Task AnInvalidPeriod_OrAnIdThatIsUsed_IsRefused()
    {
        var roomId = await ARoomAsync();
        var reservationId = await AReservationAsync(roomId, confirmed: false);

        await (await Reception.ReserveAsync(Guid.NewGuid(), Hotels.A, roomId, new(20, 20))).ShouldBeRefusedAsync("period.invalid");
        await (await Reception.ReserveAsync(reservationId, Hotels.A, roomId, Later)).ShouldBeRefusedAsync("reservation.already-made");
        await (await Reception.ChangePeriodAsync(reservationId, new(20, 20))).ShouldBeRefusedAsync("period.invalid");

        (await Reception.ReservationsAsync()).Total.Should().Be(1);
        await ShouldBeAsync(reservationId, "Pending", Stay);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AChangedPeriod_IsOnlyAProposal_UntilItIsConfirmed(bool confirmed)
    {
        var roomId = await ARoomAsync();
        var reservationId = await AReservationAsync(roomId, confirmed);

        await (await Reception.ChangePeriodAsync(reservationId, Later)).ShouldBeOkAsync();

        await ShouldBeAsync(reservationId, StatusOf(confirmed), Stay, proposed: Later);
        await ShouldBeTakenAsync(roomId, Stay, Later);

        await (await Reception.ConfirmAsync(reservationId)).ShouldBeOkAsync();

        await ShouldBeAsync(reservationId, "Confirmed", Later);
        await ShouldBecomeFreeAsync(roomId, Stay);
        await ShouldBeTakenAsync(roomId, Later);
    }

    [Theory]
    [InlineData(8, 17)]     // longer
    [InlineData(11, 14)]    // shorter
    [InlineData(12, 18)]    // shifted
    public async Task AChangedPeriod_ThatSharesADayWithTheHeldOne_IsRefused(int from, int to)
    {
        var roomId = await ARoomAsync();
        var reservationId = await AReservationAsync(roomId, confirmed: true);

        await (await Reception.ChangePeriodAsync(reservationId, new(from, to))).ShouldBeRefusedAsync("room.not-available");

        await ShouldBeAsync(reservationId, "Confirmed", Stay);
        await ShouldBeTakenAsync(roomId, Stay);
    }

    [Fact]
    public async Task AChangedPeriod_ThatOnlyTouchesTheHeldOne_IsAccepted()
    {
        var roomId = await ARoomAsync();
        var reservationId = await AReservationAsync(roomId, confirmed: true);

        await (await Reception.ChangePeriodAsync(reservationId, new(15, 20))).ShouldBeOkAsync();
        await (await Reception.ConfirmAsync(reservationId)).ShouldBeOkAsync();

        await ShouldBeAsync(reservationId, "Confirmed", new(15, 20));
        await ShouldBecomeFreeAsync(roomId, Stay);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AChange_ThatIsRefused_LeavesTheReservationAndItsClaim(bool confirmed)
    {
        var roomId = await ARoomAsync();
        var reservationId = await AReservationAsync(roomId, confirmed);
        await AReservationAsync(roomId, confirmed: false, Later);

        await (await Reception.ChangePeriodAsync(reservationId, Later)).ShouldBeRefusedAsync("room.not-available");

        await ShouldBeAsync(reservationId, StatusOf(confirmed), Stay);
        await ShouldBeTakenAsync(roomId, Stay);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AChange_ThatFails_LeavesTheReservationAndItsClaim(bool confirmed)
    {
        var roomId = await ARoomAsync();
        var reservationId = await AReservationAsync(roomId, confirmed);

        _system.Saves.FailClaims = true;
        (await Reception.ChangePeriodAsync(reservationId, Later)).StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        _system.Saves.FailClaims = false;

        await ShouldBeAsync(reservationId, StatusOf(confirmed), Stay);
        await ShouldBeTakenAsync(roomId, Stay);
        await ShouldBecomeFreeAsync(roomId, Later);
    }

    /// <summary>A pending reservation loses its own hold first: it is older than the one of the proposal.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AChange_ThatIsNotConfirmedInTime_ChangesNothing_AndIsWithdrawn(bool confirmed)
    {
        var roomId = await ARoomAsync();
        var reservationId = await AReservationAsync(roomId, confirmed);
        await (await Reception.ChangePeriodAsync(reservationId, Later)).ShouldBeOkAsync();

        _system.Clock.Advance(MoreThanTheTimeToConfirm);

        await (await Reception.ConfirmAsync(reservationId)).ShouldBeRefusedAsync("hold.expired");
        await ShouldBeAsync(reservationId, StatusOf(confirmed), Stay, proposed: Later);
        await ShouldBecomeFreeAsync(roomId, Later);
        if (confirmed)
        {
            await ShouldBeTakenAsync(roomId, Stay);
        }

        (await Reception.OverdueAsync()).Items.Select(r => r.ReservationId).Should().Equal(reservationId);

        await (await Reception.WithdrawChangeAsync(reservationId)).ShouldBeOkAsync();

        await ShouldBeAsync(reservationId, StatusOf(confirmed), Stay);
        (await Reception.OverdueAsync()).Total.Should().Be(confirmed ? 0 : 1, "a pending reservation is overdue itself");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AWithdrawnChange_FreesItsDays_AndKeepsStatusAndPeriod(bool confirmed)
    {
        var roomId = await ARoomAsync();
        var reservationId = await AReservationAsync(roomId, confirmed);
        await (await Reception.ChangePeriodAsync(reservationId, Later)).ShouldBeOkAsync();

        await (await Reception.WithdrawChangeAsync(reservationId)).ShouldBeOkAsync();
        await (await Reception.WithdrawChangeAsync(reservationId)).ShouldBeOkAsync();

        await ShouldBeAsync(reservationId, StatusOf(confirmed), Stay);
        await ShouldBecomeFreeAsync(roomId, Later);
        await ShouldBeTakenAsync(roomId, Stay);
        await Reception.ReservedAsync(Hotels.A, roomId, Later);
    }

    [Fact]
    public async Task AnotherChange_GivesUpTheEarlierProposal_UnlessTheyShareADay()
    {
        var roomId = await ARoomAsync();
        var reservationId = await AReservationAsync(roomId, confirmed: true);
        await (await Reception.ChangePeriodAsync(reservationId, Later)).ShouldBeOkAsync();

        await (await Reception.ChangePeriodAsync(reservationId, new(22, 27))).ShouldBeRefusedAsync("room.not-available");
        await ShouldBeAsync(reservationId, "Confirmed", Stay, proposed: Later);
        await ShouldBeTakenAsync(roomId, Stay, Later);

        await (await Reception.ChangePeriodAsync(reservationId, Latest)).ShouldBeOkAsync();
        await ShouldBeAsync(reservationId, "Confirmed", Stay, proposed: Latest);
        await ShouldBecomeFreeAsync(roomId, Later);
        await ShouldBeTakenAsync(roomId, Stay, Latest);
    }

    [Fact]
    public async Task Cancelling_FreesThePeriod_AndTheProposedOne()
    {
        var roomId = await ARoomAsync();
        var reservationId = await AReservationAsync(roomId, confirmed: true);
        await (await Reception.ChangePeriodAsync(reservationId, Later)).ShouldBeOkAsync();

        await (await Reception.CancelAsync(reservationId)).ShouldBeOkAsync();

        await ShouldBecomeFreeAsync(roomId, Stay, Later);
    }

    [Fact]
    public async Task AHold_EndsAfterItsTime_AndTheReservationIsOverdue()
    {
        var roomId = await ARoomAsync();
        var reservationId = await AReservationAsync(roomId, confirmed: false);
        var confirmedInTime = await AReservationAsync(roomId, confirmed: true, Later);
        (await Reception.OverdueAsync()).Total.Should().Be(0);

        _system.Clock.Advance(MoreThanTheTimeToConfirm);

        await ShouldBecomeFreeAsync(roomId, Stay);
        await ShouldBeTakenAsync(roomId, Later);
        await (await Reception.ConfirmAsync(reservationId)).ShouldBeRefusedAsync("hold.expired");
        await ShouldBeAsync(reservationId, "Pending", Stay);
        var overdue = await Reception.OverdueAsync();
        overdue.Items.Should().ContainSingle().Which.RoomName.Should().Be("101");
        overdue.Items.Single().ReservationId.Should().Be(reservationId).And.NotBe(confirmedInTime);

        await (await Reception.CancelAsync(reservationId)).ShouldBeOkAsync();
        (await Reception.OverdueAsync()).Total.Should().Be(0);
    }

    [Fact]
    public async Task Lists_AreOrderedByArrival_AndPaged()
    {
        var roomId = await ARoomAsync();
        var second = await AReservationAsync(roomId, confirmed: false, Later);
        var first = await AReservationAsync(roomId, confirmed: false, Stay);

        var all = await Reception.ReservationsAsync();
        var page = await Reception.ReservationsAsync("?skip=1&take=1");

        all.Items.Select(r => r.ReservationId).Should().Equal(first, second);
        (page.Total, page.Items.Single().ReservationId).Should().Be((2, second));
    }

    [Fact]
    public async Task WithoutAToken_OrWithoutTheRole_NothingIsDone()
    {
        var roomId = await ARoomAsync();
        var reservationId = await AReservationAsync(roomId, confirmed: false);

        var anonymous = _system.Reservations(null);
        (await anonymous.GetAsync("/api/reservations")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await anonymous.CancelAsync(reservationId)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        foreach (var user in new[] { Users.Nobody, Users.PlannerOfA })
        {
            var client = _system.Reservations(user);
            foreach (var response in new[]
                     {
                         await client.GetAsync("/api/reservations"),
                         await client.GetAsync("/api/reservations/overdue"),
                         await client.ReserveAsync(Guid.NewGuid(), Hotels.A, roomId, Later),
                         await client.ChangePeriodAsync(reservationId, Later),
                         await client.WithdrawChangeAsync(reservationId),
                         await client.ConfirmAsync(reservationId),
                         await client.CancelAsync(reservationId)
                     })
            {
                response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
            }
        }

        await ShouldBeAsync(reservationId, "Pending", Stay);
    }

    [Fact]
    public async Task ReceptionOfOneHotel_SeesAndChangesNothingOfAnother()
    {
        var roomId = await ARoomAsync();
        var reservationId = await AReservationAsync(roomId, confirmed: false);
        var receptionOfB = _system.Reservations(Users.ReceptionOfB);
        _system.Clock.Advance(MoreThanTheTimeToConfirm);

        (await receptionOfB.ReservationsAsync()).Total.Should().Be(0);
        (await receptionOfB.ReservationsAsync($"?hotelId={Hotels.A}")).Total.Should().Be(0);
        (await receptionOfB.OverdueAsync()).Total.Should().Be(0);
        (await receptionOfB.ReserveAsync(Guid.NewGuid(), Hotels.A, roomId, Later)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        foreach (var id in new[] { reservationId, Guid.NewGuid() })    // one that exists answers as one that does not
        {
            foreach (var response in new[]
                     {
                         await receptionOfB.ChangePeriodAsync(id, Later),
                         await receptionOfB.WithdrawChangeAsync(id),
                         await receptionOfB.ConfirmAsync(id),
                         await receptionOfB.CancelAsync(id)
                     })
            {
                response.StatusCode.Should().Be(HttpStatusCode.NotFound);
            }
        }

        await ShouldBeAsync(reservationId, "Pending", Stay);
    }
}
