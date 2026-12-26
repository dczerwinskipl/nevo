namespace NEvo.Booking.Reservations.Domain;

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

    /// <summary>Today, in UTC, is not the future: its day has already begun.</summary>
    public bool StartsAfter(DateTimeOffset now) => Start > DateOnly.FromDateTime(now.UtcDateTime);
}
