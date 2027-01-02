using NEvo.Authorization;

namespace NEvo.Booking.Availability.Authorization;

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
