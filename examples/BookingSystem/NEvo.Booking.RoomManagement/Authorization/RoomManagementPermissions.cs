using NEvo.Authorization;

namespace NEvo.Booking.RoomManagement.Authorization;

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
