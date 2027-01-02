namespace NEvo.Booking.Tests;

/// <summary>The clock of the machine, which a test moves ahead instead of waiting. Timers are not affected.</summary>
public sealed class TestClock : TimeProvider
{
    private TimeSpan _ahead;

    private DateTimeOffset? _frozen;

    public void Advance(TimeSpan by) => _ahead += by;

    /// <summary>
    /// Stops the clock at the moment it shows, so that only <see cref="Advance"/> moves it. With an offset the same moment is told
    /// in that offset.
    /// </summary>
    public void Freeze(TimeSpan offset = default)
    {
        _frozen = GetUtcNow().ToOffset(offset);
        _ahead = TimeSpan.Zero;
    }

    public override DateTimeOffset GetUtcNow() => (_frozen ?? base.GetUtcNow()) + _ahead;
}
