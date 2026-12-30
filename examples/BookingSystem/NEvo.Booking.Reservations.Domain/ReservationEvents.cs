namespace NEvo.Booking.Reservations.Domain;

/// <summary>A reservation no longer wants the claim of one of its periods.</summary>
public sealed record HoldGivenUp(ReservationId Reservation, HoldId Hold) : IDomainEvent;

/// <summary>A reservation is cancelled, which is final.</summary>
public sealed record Cancelled(ReservationId Reservation) : IDomainEvent;
