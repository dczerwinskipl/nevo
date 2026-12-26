namespace NEvo.Booking.RoomManagement.Domain;

public static class Refusals
{
    public static Refusal RoomInactive { get; } = new("room.inactive", "The room is inactive.");

    public static Refusal InvalidName { get; } = new("room.invalid-name", "A room needs a name.");

    public static Refusal InvalidCapacity { get; } = new("room.invalid-capacity", "The capacity of a room is at least one.");

    public static Refusal RoomAlreadyRegistered { get; } = new("room.already-registered", "A room with this id is registered already.");

    public static Refusal MissingId { get; } = new("room.missing-id", "A room needs an id.");

    public static Refusal NameTooLong { get; } = new("room.name-too-long", "The name of a room is at most 100 characters.");

    public static Refusal HotelAlreadyAdded { get; } = new("hotel.already-added", "A hotel with this id is in the list already.");

    public static Refusal HotelMissingId { get; } = new("hotel.missing-id", "A hotel needs an id.");

    public static Refusal HotelInvalidName { get; } = new("hotel.invalid-name", "A hotel needs a name.");

    public static Refusal HotelNameTooLong { get; } = new("hotel.name-too-long", "The name of a hotel is at most 100 characters.");

    public static Refusal HotelHasRooms { get; } = new("hotel.has-rooms", "A hotel with rooms cannot be deleted.");
}
