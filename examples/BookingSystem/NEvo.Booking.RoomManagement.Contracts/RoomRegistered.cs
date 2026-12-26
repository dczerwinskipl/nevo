using NEvo.Messaging.Attributes;
using NEvo.Messaging.Events;

namespace NEvo.Booking.RoomManagement.Contracts;

/// <summary>A hotel has a new room. The room id is the order key.</summary>
public sealed record RoomRegistered([property: PartitionKey(Type = "room")] Guid RoomId, Guid HotelId) : Event;
