namespace NEvo.Booking.Availability.Contracts;

/// <summary>
/// The codes that the commands of Availability can be refused with. The domain of Availability is their source; they are repeated
/// here because a Contracts project may not reference it, and a test compares both. A lost race has the general code of NEvo,
/// <c>concurrency-conflict</c>.
/// </summary>
public static class AvailabilityRefusalCodes
{
    public const string RoomNotAvailable = "room.not-available";

    public const string RoomUnknown = "room.unknown";

    public const string HoldExpired = "hold.expired";
}
