using NEvo.Booking.RoomManagement.Domain;
using NEvo.Messaging.Context;

namespace NEvo.Booking.RoomManagement.UseCases;

/// <summary>Absent and not-visible rooms are the same 404: nothing reveals that a hidden room exists.</summary>
public sealed class RoomNotFoundException(Guid roomId) : ResourceNotFoundException($"Room {roomId} not found.");

/// <summary>Absent and not-visible hotels are the same 404, as for rooms.</summary>
public sealed class HotelNotFoundException(Guid hotelId) : ResourceNotFoundException($"Hotel {hotelId} not found.");

/// <summary>The one place where a refusal of the domain becomes a refusal of a message, with the same code and message.</summary>
internal static class RefusalTranslation
{
    public static Exception ToException(this Refusal refusal) => new MessageRefusedException(refusal.Code, refusal.Message);
}
