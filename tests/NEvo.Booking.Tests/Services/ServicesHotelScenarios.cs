using Microsoft.Extensions.DependencyInjection;
using NEvo.Booking.Tests.Scenarios;

namespace NEvo.Booking.Tests.Services;

public sealed class ServicesHotelScenarios : HotelScenarios
{
    protected override async Task<IBookingSystem> StartAsync(IReadOnlyList<User> users) =>
        await ServicesSystem.StartAsync(new(users));
}

// The same scenarios with the roles in the tokens.
public sealed class ClaimsRolesHotelScenarios : HotelScenarios
{
    protected override async Task<IBookingSystem> StartAsync(IReadOnlyList<User> users) =>
        await ServicesSystem.StartAsync(new(users) { Mode = BookingRoleSources.ClaimsRoles });
}
