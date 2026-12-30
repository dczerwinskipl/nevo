namespace NEvo.Booking.Availability.Domain;

public enum MaintenanceStatus
{
    Planned,
    Completed,
    Cancelled
}

/// <summary>Maintenance of a room. It claims its period only while it is planned.</summary>
public sealed class Maintenance
{
    internal Maintenance(MaintenanceId id, Period period)
    {
        Id = id;
        Period = period;
    }

    // For persistence, which cannot pass a period to a constructor.
    private Maintenance()
    {
        Period = null!;
    }

    public MaintenanceId Id { get; private set; }

    public Period Period { get; private set; }

    public MaintenanceStatus Status { get; private set; } = MaintenanceStatus.Planned;

    internal void ChangePeriod(Period period) => Period = period;

    internal void Complete() => Status = MaintenanceStatus.Completed;

    internal void Cancel() => Status = MaintenanceStatus.Cancelled;
}
