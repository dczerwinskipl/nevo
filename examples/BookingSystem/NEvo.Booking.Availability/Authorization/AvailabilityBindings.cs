using NEvo.Authorization;
using NEvo.Booking.Availability.Domain;

namespace NEvo.Booking.Availability.Authorization;

internal sealed class AvailabilityBindings : IScopeBindingProvider
{
    // The condition adds no rule: a deactivated room is never free. It keeps such a room out of what is read for the question.
    public void Configure(ScopeBindingBuilder bindings) =>
        bindings.For<Room>()
            .Dimension(HotelScope.Hotel, room => (Guid)room.HotelId)
            .Condition<ReadAvailability>((room, _) => room.IsActive);
}
