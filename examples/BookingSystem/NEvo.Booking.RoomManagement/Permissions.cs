using NEvo.Authorization;
using NEvo.Booking.RoomManagement.Domain;

namespace NEvo.Booking.RoomManagement;

/// <summary>The hotel is only an id and the scope of the roles.</summary>
public static class HotelScope
{
    public static readonly ScopeDimension<Guid> Hotel = new("hotel");
}

public sealed class ReadRooms : IPermissionDefinition
{
    public static PermissionDescriptor Descriptor { get; } =
        Permission.Define("rooms.read", "Read rooms").InGroup("rooms").ScopedBy(HotelScope.Hotel);
}

public sealed class ManageRooms : IPermissionDefinition
{
    public static PermissionDescriptor Descriptor { get; } =
        Permission.Define("rooms.manage", "Register, change and deactivate rooms").InGroup("rooms").ScopedBy(HotelScope.Hotel);
}

internal sealed class RoomManagementBindings : IScopeBindingProvider
{
    public void Configure(ScopeBindingBuilder bindings)
    {
        bindings.For<Room>().Dimension(HotelScope.Hotel, room => room.HotelId);
        bindings.For<RegisterRoom>().Dimension(HotelScope.Hotel, command => command.HotelId);
    }
}
