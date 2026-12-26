namespace NEvo.Booking.Tests;

/// <summary>The clock of the machine, which a test moves ahead instead of waiting. Timers are not affected.</summary>
public sealed class TestClock : TimeProvider
{
    private TimeSpan _ahead;

    public void Advance(TimeSpan by) => _ahead += by;

    public override DateTimeOffset GetUtcNow() => base.GetUtcNow() + _ahead;
}
