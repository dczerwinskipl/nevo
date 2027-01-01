using NEvo.Authorization;

namespace NEvo.Booking.Reservations.Authorization;

/// <summary>The hotel is only an id and the scope of the roles. Each module declares the dimension for itself.</summary>
public static class HotelScope
{
    public static readonly ScopeDimension<Guid> Hotel = new("hotel");
}
