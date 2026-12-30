using NEvo.Messaging.Context;

namespace NEvo.Booking.Reservations;

/// <summary>Absent and not-visible reservations are the same 404: nothing reveals that a hidden reservation exists.</summary>
public sealed class ReservationNotFoundException(Guid reservationId) : ResourceNotFoundException($"Reservation {reservationId} not found.");
