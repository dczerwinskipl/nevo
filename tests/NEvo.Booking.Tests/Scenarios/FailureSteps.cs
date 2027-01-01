using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NEvo.Booking.Operations;
using NEvo.Booking.Reservations;

namespace NEvo.Booking.Tests.Scenarios;

/// <summary>Steps that the scenarios and the tests of failures in both setups share.</summary>
internal static class FailureSteps
{
    public static readonly Days Stay = new(10, 15);
    public static readonly Days Later = new(20, 25);
    public static readonly TimeSpan MoreThanTheTimeToConfirm = TimeSpan.FromMinutes(16);

    // Long enough for the repetitions of the resilience handler against a stopped service.
    public static readonly TimeSpan ARestart = TimeSpan.FromSeconds(90);

    /// <summary>A room that Availability has heard of; of hotel A without <paramref name="hotelId"/>.</summary>
    public static async Task<Guid> ARoomAsync(this IBookingSystem system, string name = "101", Guid? hotelId = null)
    {
        var hotel = hotelId ?? Hotels.A;
        var manager = hotel == Hotels.A ? Users.ManagerOfA : Users.ManagerOfB;
        var roomId = await system.RoomManagement(manager).RegisteredAsync(hotel, name);
        await Eventually.HoldsAsync(async () =>
            (await system.Availability(manager).FreeRoomsAsync(Stay)).Should().Contain(roomId));
        return roomId;
    }

    public static async Task<Guid> AConfirmedReservationAsync(this IBookingSystem system, Guid roomId, Days days)
    {
        var reception = system.Reservations(Users.ReceptionOfA);
        var reservationId = await reception.ReservedAsync(Hotels.A, roomId, days);
        await (await reception.ConfirmAsync(reservationId)).ShouldBeOkAsync();
        return reservationId;
    }

    public static async Task ShouldBeAsync(
        this IBookingSystem system, Guid reservationId, string status, Days days, Days? proposed = null)
    {
        var reservation = (await system.Reservations(Users.ReceptionOfA).ReservationsAsync("?take=100"))
            .Items.Single(r => r.ReservationId == reservationId);
        (reservation.Status, reservation.Start, reservation.End).Should().Be((status, days.Start, days.End));
        (reservation.Proposal?.Start, reservation.Proposal?.End).Should().Be((proposed?.Start, proposed?.End));
    }

    public static async Task ShouldBeTakenAsync(this IBookingSystem system, Guid roomId, Days days) =>
        (await system.Availability(Users.ReceptionOfA).FreeRoomsAsync(days)).Should().NotContain(roomId, $"{days} is taken");

    /// <summary>Free now, without waiting for an event.</summary>
    public static async Task ShouldBeFreeAsync(this IBookingSystem system, Guid roomId, Days days) =>
        (await system.Availability(Users.ReceptionOfA).FreeRoomsAsync(days)).Should().Contain(roomId, $"{days} is free");

    public static Task ShouldBecomeFreeAsync(this IBookingSystem system, Guid roomId, Days days, TimeSpan? timeout = null) =>
        Eventually.HoldsAsync(() => system.ShouldBeFreeAsync(roomId, days), timeout);

    public static async Task<IEnumerable<Guid>> OverdueIdsAsync(this IBookingSystem system) =>
        (await system.Reservations(Users.ReceptionOfA).OverdueAsync()).Items.Select(r => r.ReservationId);

    /// <summary>
    /// Temporary stand-in for D-14 until row 6 stops recording an open operation before dispatch, so tests can exercise changed
    /// contents at the hold boundary after a failed try.
    /// </summary>
    public static async Task RemoveOpenOperationAsync(this IBookingSystem system, Guid operationId)
    {
        await using var scope = system.ServicesOf(Module.Reservations).CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ReservationsDbContext>();
        await db.Set<UserOperation>().Where(x => x.OperationId == operationId && x.State == Outcome.Open).ExecuteDeleteAsync();
    }
}
