using NEvo.Booking.Tests.Scenarios;

namespace NEvo.Booking.Tests.Monolith;

public sealed class MonolithRoomScenarios : RoomScenarios
{
    protected override Task<IBookingSystem> StartAsync(IReadOnlyList<User> users) =>
        Task.FromResult<IBookingSystem>(new MonolithSystem(users));
}
