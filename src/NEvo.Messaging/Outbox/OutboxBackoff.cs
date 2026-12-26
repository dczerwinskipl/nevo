namespace NEvo.Messaging.Outbox;

internal static class OutboxBackoff
{
    private static readonly TimeSpan Shortest = TimeSpan.FromMilliseconds(1);

    /// <summary>One second, doubled for every earlier pause, at most <paramref name="maximum"/>.</summary>
    public static TimeSpan Pause(int earlierPauses, TimeSpan maximum)
    {
        var pause = TimeSpan.FromSeconds(Math.Pow(2, Math.Min(earlierPauses, 30)));
        var limited = pause < maximum ? pause : maximum;
        return limited > Shortest ? limited : Shortest;
    }
}
