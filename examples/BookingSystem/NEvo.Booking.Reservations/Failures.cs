using NEvo.Booking.Reservations.Domain;
using NEvo.Messaging.Context;

namespace NEvo.Booking.Reservations;

/// <summary>Absent and not-visible reservations are the same 404: nothing reveals that a hidden reservation exists.</summary>
public sealed class ReservationNotFoundException(Guid reservationId) : ResourceNotFoundException($"Reservation {reservationId} not found.");

/// <summary>The one place where a refusal of the domain becomes a refusal of a message, with the same code and message.</summary>
internal static class RefusalTranslation
{
    public static Exception ToException(this Refusal refusal) => new MessageRefusedException(refusal.Code, refusal.Message);
}
