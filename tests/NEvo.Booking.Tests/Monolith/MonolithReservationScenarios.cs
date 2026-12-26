using NEvo.Booking.Tests.Scenarios;

namespace NEvo.Booking.Tests.Monolith;

public sealed class MonolithReservationScenarios : ReservationScenarios
{
    protected override Task<IBookingSystem> StartAsync(IReadOnlyList<User> users) =>
        Task.FromResult<IBookingSystem>(new MonolithSystem(users));
}
