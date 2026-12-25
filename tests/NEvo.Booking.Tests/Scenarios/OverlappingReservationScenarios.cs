using FluentAssertions;

namespace NEvo.Booking.Tests.Scenarios;

/// <summary>
/// A second operation on a reservation whose changed period is being confirmed. It reads the old state, so without a version both
/// would succeed, and the reservation could show a period without a claim. Only SQL Server lets the two overlap.
/// </summary>
internal static class OverlappingReservationScenarios
{
    private static readonly Days Stay = new(10, 15);
    private static readonly Days Later = new(20, 25);

    public static async Task DuringASlowConfirmationAsync(IBookingSystem system, string secondOperation)
    {
        var manager = system.Availability(Users.ManagerOfA);
        var reception = system.Reservations(Users.ReceptionOfA);
        var roomId = await system.RoomManagement(Users.ManagerOfA).RegisteredAsync(Hotels.A, "101");
        await Eventually.HoldsAsync(async () => (await manager.FreeRoomsAsync(Stay)).Should().Equal(roomId));
        var reservationId = await reception.ReservedAsync(Hotels.A, roomId, Stay);
        await (await reception.ConfirmAsync(reservationId)).ShouldBeOkAsync();
        await (await reception.ChangePeriodAsync(reservationId, Later)).ShouldBeOkAsync();

        var slow = system.Saves.PauseNextConfirmation();
        var confirmation = reception.ConfirmAsync(reservationId);
        await slow.Reached.WaitAsync(TimeSpan.FromSeconds(20));
        var secondHasRead = system.Saves.NextReservationSave();
        var second = secondOperation switch
        {
            "withdraw" => reception.WithdrawChangeAsync(reservationId),
            "change" => reception.ChangePeriodAsync(reservationId, new(26, 30)),
            _ => reception.CancelAsync(reservationId)
        };
        await secondHasRead.WaitAsync(TimeSpan.FromSeconds(20));
        slow.Release();

        await (await confirmation).ShouldBeOkAsync();
        await (await second).ShouldBeRefusedAsync("reservation.changed-meanwhile");
        var reservation = (await reception.ReservationsAsync()).Items.Should().ContainSingle().Which;
        (reservation.Status, reservation.Start, reservation.Proposal).Should().Be(("Confirmed", Later.Start, null));
        await Eventually.HoldsAsync(async () => (await manager.FreeRoomsAsync(Stay)).Should().Equal(roomId));
        (await manager.FreeRoomsAsync(Later)).Should().BeEmpty("the confirmed period keeps its claim");
    }
}
