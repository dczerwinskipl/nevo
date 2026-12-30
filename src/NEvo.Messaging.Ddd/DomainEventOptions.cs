namespace NEvo.Messaging.Ddd;

/// <summary>
/// Host-wide rules for aggregates that collect their events. They do not apply to event sourcing. Configure on the host,
/// not inside individual modules.
/// </summary>
public sealed class DomainEventOptions
{
    /// <summary>Dispatching outside a transaction is an error. Applies to the whole host. Default: true.</summary>
    public bool RequireTransaction { get; set; } = true;

    /// <summary>The host does not start without a check for forgotten events. Applies to the whole host. Default: true.</summary>
    public bool RequireUndispatchedEventCheck { get; set; } = true;

    /// <summary>Set by <c>AddDomainEvents()</c>. Without it, as with event sourcing alone, the two rules are not applied.</summary>
    internal bool AggregatesCollectEvents { get; set; }
}
