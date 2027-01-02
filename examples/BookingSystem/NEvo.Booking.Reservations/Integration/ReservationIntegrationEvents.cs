using Microsoft.Extensions.DependencyInjection;
using NEvo.Booking.Reservations.Contracts;
using NEvo.Booking.Reservations.Domain;

namespace NEvo.Booking.Reservations.Integration;

/// <summary>What other modules hear of a reservation.</summary>
internal static class ReservationIntegrationEvents
{
    public static IServiceCollection AddReservationIntegrationEvents(this IServiceCollection services) => services
        .AddIntegrationEventMapping<Reservation, HoldGivenUp, PeriodGivenUp>(e => new(e.Reservation.Value, e.Hold.Value))
        .AddIntegrationEventMapping<Reservation, Cancelled, ReservationCancelled>(e => new(e.Reservation.Value));
}
