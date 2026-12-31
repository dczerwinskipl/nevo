using NEvo.Authorization;
using NEvo.Booking.Reservations.Domain;

namespace NEvo.Booking.Reservations;

/// <summary>The hotel is only an id and the scope of the roles. Each module declares the dimension for itself.</summary>
public static class HotelScope
{
    public static readonly ScopeDimension<Guid> Hotel = new("hotel");
}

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

internal sealed record ReservationScope(Guid HotelId);

internal sealed class ReservationsBindings : IScopeBindingProvider
{
    public void Configure(ScopeBindingBuilder bindings)
    {
        bindings.For<Reservation>().Dimension(HotelScope.Hotel, reservation => (Guid)reservation.HotelId);
        bindings.For<ReservationScope>().Dimension(HotelScope.Hotel, scope => scope.HotelId);
        bindings.For<ReserveRoom>().Dimension(HotelScope.Hotel, command => command.HotelId);
    }
}
