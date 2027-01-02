using NEvo.Authorization;

namespace NEvo.Booking.RoomManagement.Service.Authorization;

/// <summary>What another service needs to use <c>/dispatch</c> of this one. No user role grants it.</summary>
public sealed class CallRoomManagement : IPermissionDefinition
{
    public static PermissionDescriptor Descriptor { get; } =
        Permission.Define("rooms.call", "Call RoomManagement from another service").InGroup("services");
}
