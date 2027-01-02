using NEvo.Authorization;

namespace NEvo.Booking.Availability.Service.Authorization;

/// <summary>What another service needs to use <c>/dispatch</c> of this one. No user role grants it.</summary>
public sealed class CallAvailability : IPermissionDefinition
{
    public static PermissionDescriptor Descriptor { get; } =
        Permission.Define("availability.call", "Call Availability from another service").InGroup("services");
}
