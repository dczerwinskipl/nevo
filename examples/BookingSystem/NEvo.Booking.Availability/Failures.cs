using NEvo.Booking.Availability.Domain;
using NEvo.Messaging.Context;

namespace NEvo.Booking.Availability;

/// <summary>Absent and not-visible rooms are the same 404: nothing reveals that a hidden room exists.</summary>
public sealed class RoomNotFoundException(Guid roomId) : ResourceNotFoundException($"Room {roomId} not found.");

/// <summary>Absent and not-visible maintenance is the same 404.</summary>
public sealed class MaintenanceNotFoundException(Guid maintenanceId) : ResourceNotFoundException($"Maintenance {maintenanceId} not found.");

/// <summary>The one place where a refusal of the domain becomes a refusal of a message, with the same code and message.</summary>
internal static class RefusalTranslation
{
    public static Exception ToException(this Refusal refusal) => new MessageRefusedException(refusal.Code, refusal.Message);
}
