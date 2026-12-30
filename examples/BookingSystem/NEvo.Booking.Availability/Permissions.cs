using NEvo.Authorization;
using NEvo.Booking.Availability.Domain;

namespace NEvo.Booking.Availability;

/// <summary>The hotel is only an id and the scope of the roles. Each module declares the dimension for itself.</summary>
public static class HotelScope
{
    public static readonly ScopeDimension<Guid> Hotel = new("hotel");
}

public sealed class ReadAvailability : IPermissionDefinition
{
    public static PermissionDescriptor Descriptor { get; } =
        Permission.Define("availability.read", "See which rooms are free").InGroup("availability").ScopedBy(HotelScope.Hotel);
}

public sealed class ManageMaintenance : IPermissionDefinition
{
    public static PermissionDescriptor Descriptor { get; } =
        Permission.Define("maintenance.manage", "Plan, change, complete and cancel maintenance")
            .InGroup("availability").ScopedBy(HotelScope.Hotel);
}

internal sealed class AvailabilityBindings : IScopeBindingProvider
{
    // The condition adds no rule: a deactivated room is never free. It keeps such a room out of what is read for the question.
    public void Configure(ScopeBindingBuilder bindings) =>
        bindings.For<Room>()
            .Dimension(HotelScope.Hotel, room => (Guid)room.HotelId)
            .Condition<ReadAvailability>((room, _) => room.IsActive);
}
