using NEvo.Authorization;
using NEvo.Booking.RoomManagement.Domain;

namespace NEvo.Booking.RoomManagement;

/// <summary>The id of a hotel is the scope of the roles, whether the hotel is in the list of hotels or not.</summary>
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

public sealed class ManageHotels : IPermissionDefinition
{
    public static PermissionDescriptor Descriptor { get; } =
        Permission.Define("hotels.manage", "Add, rename and delete hotels").InGroup("hotels").ScopedBy(HotelScope.Hotel);
}

internal sealed record RoomManagementScope(Guid HotelId);

internal sealed class RoomManagementBindings : IScopeBindingProvider
{
    public void Configure(ScopeBindingBuilder bindings)
    {
        bindings.For<Room>().Dimension(HotelScope.Hotel, room => room.HotelId);
        bindings.For<RoomManagementScope>().Dimension(HotelScope.Hotel, scope => scope.HotelId);
        bindings.For<RegisterRoom>().Dimension(HotelScope.Hotel, command => command.HotelId);
        bindings.For<Hotel>().Dimension(HotelScope.Hotel, hotel => hotel.Id);
        bindings.For<AddHotel>().Dimension(HotelScope.Hotel, command => command.HotelId);
    }
}
