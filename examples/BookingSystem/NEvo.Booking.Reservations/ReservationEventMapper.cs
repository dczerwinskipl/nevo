using NEvo.Booking.Reservations.Contracts;
using NEvo.Booking.Reservations.Domain;
using NEvo.Ddd;
using NEvo.Messaging.Ddd;
using NEvo.Messaging.Events;

namespace NEvo.Booking.Reservations;

/// <summary>What other modules hear of one change of a reservation.</summary>
internal sealed class ReservationEventMapper : IIntegrationEventMapper<Reservation>
{
    // Cancelling gives up up to two holds. Other modules hear one event.
    public IEnumerable<Event> Map(IReadOnlyList<IDomainEvent> raised) =>
        raised.OfType<Cancelled>().SingleOrDefault() is { } cancelled
            ? [new ReservationCancelled(cancelled.Reservation.Value)]
            : raised.OfType<HoldGivenUp>().Select(given => new PeriodGivenUp(given.Reservation.Value, given.Hold.Value));
}
