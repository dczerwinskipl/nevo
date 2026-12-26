using NEvo.Messaging.Attributes;
using NEvo.Messaging.Events;

namespace NEvo.Booking.RoomManagement.Contracts;

/// <summary>A room takes no new claims. Deactivation is final. The room id is the order key.</summary>
public sealed record RoomDeactivated([property: PartitionKey(Type = "room")] Guid RoomId, Guid HotelId) : Event;
