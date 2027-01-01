using NEvo.Authorization;
using NEvo.Booking.RoomManagement.Domain;
using NEvo.Booking.RoomManagement.UseCases;

namespace NEvo.Booking.RoomManagement.Authorization;

internal sealed class RoomManagementBindings : IScopeBindingProvider
{
    public void Configure(ScopeBindingBuilder bindings)
    {
        bindings.For<Room>().Dimension(HotelScope.Hotel, room => room.HotelId);
        bindings.For<RegisterRoom>().Dimension(HotelScope.Hotel, command => command.HotelId);
        bindings.For<ChangeRoom>().Dimension(HotelScope.Hotel, command => command.HotelId);
        bindings.For<DeactivateRoom>().Dimension(HotelScope.Hotel, command => command.HotelId);
        bindings.For<Hotel>().Dimension(HotelScope.Hotel, hotel => hotel.Id);
        bindings.For<AddHotel>().Dimension(HotelScope.Hotel, command => command.HotelId);
        bindings.For<RenameHotel>().Dimension(HotelScope.Hotel, command => command.HotelId);
        bindings.For<DeleteHotel>().Dimension(HotelScope.Hotel, command => command.HotelId);
    }
}
