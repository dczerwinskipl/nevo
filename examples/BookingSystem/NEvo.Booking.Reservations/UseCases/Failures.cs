using NEvo.Messaging.Context;

namespace NEvo.Booking.Reservations.UseCases;

/// <summary>
/// A 404. For a command: the reservation is unknown, or not in the hotel the command names; a hotel without the right is a 403
/// before that. For <see cref="GetReservation"/>: it is unknown or in a hotel the caller may not read, which are told apart by
/// nothing.
/// </summary>
public sealed class ReservationNotFoundException(Guid reservationId) : ResourceNotFoundException($"Reservation {reservationId} not found.");
