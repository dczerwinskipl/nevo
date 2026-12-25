namespace NEvo.Booking.Availability.Domain;

/// <summary>Whole days from <see cref="Start"/> up to, but without, <see cref="End"/>.</summary>
public sealed record Period
{
    private Period(DateOnly start, DateOnly end)
    {
        Start = start;
        End = end;
    }

    public DateOnly Start { get; }

    public DateOnly End { get; }

    public static Either<Refusal, Period> Create(DateOnly start, DateOnly end) =>
        start < end ? new Period(start, end) : Refusals.InvalidPeriod;

    /// <summary>Periods that only touch do not overlap.</summary>
    public bool Overlaps(Period other) => Start < other.End && other.Start < End;
}
