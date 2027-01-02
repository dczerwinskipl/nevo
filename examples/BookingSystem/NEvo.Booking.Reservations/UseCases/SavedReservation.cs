namespace NEvo.Booking.Reservations.UseCases;

/// <summary>The new version produced by a reservation command.</summary>
public sealed record SavedReservation(Guid Version);
