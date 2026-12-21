namespace NEvo.Messaging.Context;

/// <summary>
/// Header keys owned by the framework. They are never accepted from, or sent to, an untrusted
/// boundary: ingress, outbox persistence and external egress strip them.
/// </summary>
public static class ReservedHeaders
{
    /// <summary>Reserved key prefix (case-insensitive).</summary>
    public const string Prefix = "nevo-auth-";

    /// <summary>Legacy client-controllable key; stripped and never admitted.</summary>
    public const string LegacyUserContext = "user-context";

    public static bool IsReserved(string key)
        => key is not null
           && (key.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase)
               || string.Equals(key, LegacyUserContext, StringComparison.OrdinalIgnoreCase));

    /// <summary>Returns a copy without reserved keys plus the removed key names.</summary>
    public static (MessageContextHeaders Headers, IReadOnlyList<string> Removed) Strip(IReadOnlyDictionary<string, string> headers)
    {
        var kept = new MessageContextHeaders();
        var removed = new List<string>();
        if (headers is null)
        {
            return (kept, removed);
        }

        foreach (var header in headers)
        {
            if (IsReserved(header.Key))
            {
                removed.Add(header.Key);
            }
            else
            {
                kept[header.Key] = header.Value;
            }
        }

        return (kept, removed);
    }
}
