using NEvo.Core;

namespace NEvo.Messaging.Outbox;

/// <summary>Where the outbox delivery sends events, and how its worker runs.</summary>
public sealed class OutboxDeliveryOptions
{
    private readonly Dictionary<Type, string[]> _routes = [];

    /// <summary>
    /// Sends events of exactly <paramref name="eventType"/> (not of derived types) to <paramref name="receivers"/>. Another call
    /// for the same type adds receivers.
    /// </summary>
    public OutboxDeliveryOptions Route(Type eventType, params string[] receivers)
    {
        Check.Null(eventType);
        Check.Null(receivers);
        foreach (var receiver in receivers)
        {
            // An empty receiver marks the rows of an application that delivers by itself.
            ArgumentException.ThrowIfNullOrWhiteSpace(receiver, nameof(receivers));
        }

        _routes[eventType] = ReceiversOf(eventType).Union(receivers, StringComparer.Ordinal).ToArray();
        return this;
    }

    public int BatchSize { get; set; } = 20;

    public TimeSpan PollInterval { get; set; } = TimeSpan.FromSeconds(1);

    public TimeSpan LeaseDuration { get; set; } = TimeSpan.FromSeconds(30);

    public int MaxAttempts { get; set; } = 10;

    public TimeSpan MaxPause { get; set; } = TimeSpan.FromMinutes(5);

    internal IReadOnlyDictionary<Type, string[]> Routes => _routes;

    internal IReadOnlyCollection<string> ReceiversOf(Type eventType) => _routes.GetValueOrDefault(eventType) ?? [];
}
