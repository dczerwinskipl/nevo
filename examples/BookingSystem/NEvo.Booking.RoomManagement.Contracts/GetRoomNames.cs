using NEvo.Messaging.Cqrs.Queries;

namespace NEvo.Booking.RoomManagement.Contracts;

/// <summary>
/// The names of rooms, for other modules to display. Unknown ids are left out. It has no permission of its own: the module that asks
/// has already decided what its caller may see.
/// </summary>
public sealed record GetRoomNames(IReadOnlyList<Guid> RoomIds) : Query<IReadOnlyList<RoomName>>;

public sealed record RoomName(Guid RoomId, string Name);
