using NEvo.Authorization;
using NEvo.Booking.Reservations.Domain;
using NEvo.Booking.Reservations.UseCases;

namespace NEvo.Booking.Reservations.Authorization;

internal sealed class ReservationsBindings : IScopeBindingProvider
{
    public void Configure(ScopeBindingBuilder bindings)
    {
        bindings.For<Reservation>().Dimension(HotelScope.Hotel, reservation => (Guid)reservation.HotelId);
        bindings.For<ReserveRoom>().Dimension(HotelScope.Hotel, command => command.HotelId);
        bindings.For<ChangeReservationPeriod>().Dimension(HotelScope.Hotel, command => command.HotelId);
        bindings.For<WithdrawPeriodChange>().Dimension(HotelScope.Hotel, command => command.HotelId);
        bindings.For<ConfirmReservation>().Dimension(HotelScope.Hotel, command => command.HotelId);
        bindings.For<CancelReservation>().Dimension(HotelScope.Hotel, command => command.HotelId);
        bindings.For<ReserveAgain>().Dimension(HotelScope.Hotel, command => command.HotelId);
    }
}
