using NEvo.Booking.Tests.Scenarios;

namespace NEvo.Booking.Tests.Services;

public sealed class ServicesRoomScenarios : RoomScenarios
{
    protected override async Task<IBookingSystem> StartAsync(IReadOnlyList<User> users) =>
        await ServicesSystem.StartAsync(new(users));
}

public sealed class ServicesAvailabilityScenarios : AvailabilityScenarios
{
    protected override async Task<IBookingSystem> StartAsync(IReadOnlyList<User> users) =>
        await ServicesSystem.StartAsync(new(users));
}

public sealed class ServicesReservationScenarios : ReservationScenarios
{
    protected override async Task<IBookingSystem> StartAsync(IReadOnlyList<User> users) =>
        await ServicesSystem.StartAsync(new(users));
}
