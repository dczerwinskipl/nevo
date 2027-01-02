using System.Net.Http.Json;
using FluentAssertions;
using static NEvo.Booking.Tests.Scenarios.FailureSteps;

namespace NEvo.Booking.Tests.Scenarios;

/// <summary>
/// An operation of a user that publishes an event, and another guest who reserves the same room while Availability handles that
/// event. Only SQL Server lets the two overlap.
/// </summary>
internal sealed class EventRaceScenario
{
    private static readonly Days OfTheOtherGuest = new(1, 5);
    private static readonly Days NeverClaimed = new(27, 30);

    private readonly IBookingSystem _system;
    private readonly string _operation;
    private readonly Guid _roomId;
    private readonly Guid _reservationId;
    private readonly Guid _operationId = Guid.CreateVersion7();
    private string? _version;

    private EventRaceScenario(IBookingSystem system, string operation, Guid roomId, Guid reservationId) =>
        (_system, _operation, _roomId, _reservationId) = (system, operation, roomId, reservationId);

    /// <summary>A room, and for an operation on a reservation a confirmed one, with a changed period where it is needed.</summary>
    public static async Task<EventRaceScenario> PrepareAsync(IBookingSystem system, string operation)
    {
        var roomId = await system.ARoomAsync();
        var reservationId = Guid.Empty;
        if (operation != "deactivate")
        {
            reservationId = await system.AConfirmedReservationAsync(roomId, Stay);
        }

        if (operation is "withdraw" or "confirm")
        {
            await (await system.Reservations(Users.ReceptionOfA).ChangePeriodAsync(reservationId, Later)).ShouldBeOkAsync();
        }

        return new(system, operation, roomId, reservationId);
    }

    public async Task<HttpResponseMessage> OperateAsync()
    {
        if (_operation == "deactivate")
        {
            var manager = _system.RoomManagement(Users.ManagerOfA);
            _version ??= (await manager.RoomsAsync()).Items.Single(room => room.RoomId == _roomId).Version;
            return await manager.PostAsJsonAsync("/api/room-management/rooms/deactivate",
                new { hotelId = Hotels.A, roomId = _roomId, operationId = _operationId, version = _version });
        }

        var reception = _system.Reservations(Users.ReceptionOfA);
        _version ??= (await reception.ReservationAsync(_reservationId)).Version;
        var path = _operation == "withdraw" ? "withdraw-change" : _operation;
        return await reception.PostAsJsonAsync($"/api/reservations/{path}",
            new { hotelId = Hotels.A, reservationId = _reservationId, operationId = _operationId, version = _version });
    }

    /// <summary>Runs the operation and changes the room before the event is saved; returns the answer of the operation.</summary>
    public async Task<HttpResponseMessage> RunAsync()
    {
        var slow = _system.Saves.PauseNextEventSave();
        var operation = OperateAsync();
        await slow.Reached.WaitAsync(TimeSpan.FromSeconds(20));
        await _system.Reservations(Users.ReceptionOfA).ReservedAsync(Hotels.A, _roomId, OfTheOtherGuest);
        slow.Release();
        return await operation;
    }

    public async Task ShouldBeUnchangedAsync()
    {
        if (_operation == "deactivate")
        {
            (await RoomStatusAsync()).Should().Be("Active");
            await _system.ShouldBeFreeAsync(_roomId, NeverClaimed);
            return;
        }

        Days? proposed = _operation == "cancel" ? null : Later;
        await _system.ShouldBeAsync(_reservationId, "Confirmed", Stay, proposed);
        await _system.ShouldBeTakenAsync(_roomId, Stay);
        if (proposed is not null)
        {
            await _system.ShouldBeTakenAsync(_roomId, Later);
        }
    }

    /// <summary>The operation is stored and Availability has followed it.</summary>
    public async Task ShouldBeDoneAsync()
    {
        switch (_operation)
        {
            case "deactivate":
                (await RoomStatusAsync()).Should().Be("Inactive");
                await _system.ShouldBeTakenAsync(_roomId, NeverClaimed);
                break;
            case "cancel":
                await _system.ShouldBeAsync(_reservationId, "Cancelled", Stay);
                await _system.ShouldBeFreeAsync(_roomId, Stay);
                break;
            case "withdraw":
                await _system.ShouldBeAsync(_reservationId, "Confirmed", Stay);
                await _system.ShouldBeTakenAsync(_roomId, Stay);
                await _system.ShouldBeFreeAsync(_roomId, Later);
                break;
            default:
                await _system.ShouldBeAsync(_reservationId, "Confirmed", Later);
                await _system.ShouldBeTakenAsync(_roomId, Later);
                await _system.ShouldBeFreeAsync(_roomId, Stay);
                break;
        }
    }

    private async Task<string> RoomStatusAsync() =>
        (await _system.RoomManagement(Users.ManagerOfA).RoomsAsync()).Items.Single(room => room.RoomId == _roomId).Status;
}
