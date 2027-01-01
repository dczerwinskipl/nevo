using NEvo.Messaging.Context;

using NEvo.Booking.Reservations.Authorization;
using NEvo.Booking.Reservations.Persistence;

namespace NEvo.Booking.Reservations.UseCases;

/// <summary>Absent and not-visible reservations are the same 404: nothing reveals that a hidden reservation exists.</summary>
public sealed class ReservationNotFoundException(Guid reservationId) : ResourceNotFoundException($"Reservation {reservationId} not found.");
