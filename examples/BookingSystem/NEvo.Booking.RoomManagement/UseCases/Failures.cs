using NEvo.Booking.RoomManagement.Domain;
using NEvo.Messaging.Context;

namespace NEvo.Booking.RoomManagement.UseCases;

/// <summary>Unknown rooms and rooms outside the hotel of the command give the same 404.</summary>
public sealed class RoomNotFoundException(Guid roomId) : ResourceNotFoundException($"Room {roomId} not found.");

/// <summary>Unknown hotels give 404; a hotel the caller has no right for is refused with 403 before loading.</summary>
public sealed class HotelNotFoundException(Guid hotelId) : ResourceNotFoundException($"Hotel {hotelId} not found.");

/// <summary>The one place where a refusal of the domain becomes a refusal of a message, with the same code and message.</summary>
internal static class RefusalTranslation
{
    public static Exception ToException(this Refusal refusal) => new MessageRefusedException(refusal.Code, refusal.Message);
}
