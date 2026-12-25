using NEvo.Messaging.Attributes;
using NEvo.Messaging.Events;

namespace NEvo.Booking.Reservations.Contracts;

/// <summary>A reservation no longer wants one of its periods: its claim, also a firm one, is not needed. The reservation id is the order key.</summary>
/// <param name="HoldId">The hold that claimed the period.</param>
public sealed record PeriodGivenUp([property: PartitionKey(Type = "reservation")] Guid ReservationId, Guid HoldId) : Event;
