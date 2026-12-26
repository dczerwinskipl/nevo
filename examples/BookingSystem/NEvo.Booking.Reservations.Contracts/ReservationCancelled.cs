using NEvo.Messaging.Attributes;
using NEvo.Messaging.Events;

namespace NEvo.Booking.Reservations.Contracts;

/// <summary>A reservation is cancelled, which is final: none of its claims is needed any more. The reservation id is the order key.</summary>
public sealed record ReservationCancelled([property: PartitionKey(Type = "reservation")] Guid ReservationId) : Event;
