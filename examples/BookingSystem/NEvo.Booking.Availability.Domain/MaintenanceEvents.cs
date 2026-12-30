namespace NEvo.Booking.Availability.Domain;

// None of these is announced to other modules: maintenance claims a period in Availability itself, so no other module has
// anything to do. Inside the module the audit trail listens.

/// <summary>New maintenance claims a period of a room.</summary>
public sealed record MaintenancePlanned(RoomId Room, MaintenanceId Maintenance) : IDomainEvent;

/// <summary>Planned maintenance has another period.</summary>
public sealed record MaintenanceChanged(RoomId Room, MaintenanceId Maintenance) : IDomainEvent;

/// <summary>Maintenance is done and claims nothing any more.</summary>
public sealed record MaintenanceCompleted(RoomId Room, MaintenanceId Maintenance) : IDomainEvent;

/// <summary>Planned maintenance will not happen.</summary>
public sealed record MaintenanceCancelled(RoomId Room, MaintenanceId Maintenance) : IDomainEvent;
