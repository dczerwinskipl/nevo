namespace NEvo.Booking.Availability.Domain;

/// <summary>The claim of a reservation on a room: a hold with an end, or firm.</summary>
public sealed class Claim
{
    internal Claim(HoldId holdId, ReservationId reservationId, Period period, DateTimeOffset? holdEndsAt)
    {
        HoldId = holdId;
        ReservationId = reservationId;
        Period = period;
        HoldEndsAt = holdEndsAt;
    }

    // For persistence, which cannot pass a period to a constructor.
    private Claim()
    {
        Period = null!;
    }

    public HoldId HoldId { get; private set; }

    public ReservationId ReservationId { get; private set; }

    public Period Period { get; private set; }

    /// <summary>Null for a firm claim.</summary>
    public DateTimeOffset? HoldEndsAt { get; private set; }

    public bool IsFirm => HoldEndsAt is null;

    /// <summary>A hold that has ended counts as absent, also at the very moment of its end.</summary>
    public bool IsValid(DateTimeOffset now) => HoldEndsAt is null || now < HoldEndsAt;

    internal void Confirm() => HoldEndsAt = null;
}
