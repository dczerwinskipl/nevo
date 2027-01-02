using NEvo.Authorization;

namespace NEvo.Booking.RoomManagement.Authorization;

/// <summary>The id of a hotel is the scope of the roles, whether the hotel is in the list of hotels or not.</summary>
public static class HotelScope
{
    public static readonly ScopeDimension<Guid> Hotel = new("hotel");
}
