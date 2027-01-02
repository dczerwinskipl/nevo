using NEvo.Authorization;

namespace NEvo.Booking.Reservations.Authorization;

public sealed class ReadReservations : IPermissionDefinition
{
    public static PermissionDescriptor Descriptor { get; } =
        Permission.Define("reservations.read", "Read reservations").InGroup("reservations").ScopedBy(HotelScope.Hotel);
}

public sealed class ManageReservations : IPermissionDefinition
{
    public static PermissionDescriptor Descriptor { get; } =
        Permission.Define("reservations.manage", "Reserve, change, confirm and cancel reservations")
            .InGroup("reservations").ScopedBy(HotelScope.Hotel);
}
