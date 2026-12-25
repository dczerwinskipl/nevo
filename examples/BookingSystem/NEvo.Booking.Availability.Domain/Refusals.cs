namespace NEvo.Booking.Availability.Domain;

public static class Refusals
{
    public static Refusal RoomNotAvailable { get; } = new("room.not-available", "The room is not available in this period.");

    public static Refusal RoomUnknown { get; } = new("room.unknown", "There is no such room.");

    public static Refusal HoldExpired { get; } = new("hold.expired", "The hold on the room has ended.");

    public static Refusal MaintenanceUnknown { get; } = new("maintenance.unknown", "There is no such maintenance.");

    public static Refusal MaintenanceNotPlanned { get; } = new("maintenance.not-planned", "Only planned maintenance can be changed.");

    public static Refusal MaintenanceAlreadyPlanned { get; } = new("maintenance.already-planned", "Maintenance with this id is planned already.");

    public static Refusal MissingMaintenanceId { get; } = new("maintenance.missing-id", "Maintenance needs an id.");

    public static Refusal InvalidPeriod { get; } = new("period.invalid", "A period ends after it starts.");

    public static Refusal RoomChangedMeanwhile { get; } = new("room.changed-meanwhile", "The room was changed meanwhile. Look again and repeat.");
}
