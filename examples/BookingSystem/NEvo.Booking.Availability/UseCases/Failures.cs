using NEvo.Messaging.Context;

namespace NEvo.Booking.Availability.UseCases;

/// <summary>Absent and not-visible rooms are the same 404: nothing reveals that a hidden room exists.</summary>
public sealed class RoomNotFoundException(Guid roomId) : ResourceNotFoundException($"Room {roomId} not found.");

/// <summary>Absent and not-visible maintenance is the same 404.</summary>
public sealed class MaintenanceNotFoundException(Guid maintenanceId) : ResourceNotFoundException($"Maintenance {maintenanceId} not found.");
