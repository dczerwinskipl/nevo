using NEvo.Core;

namespace NEvo.Messaging.Web;

/// <summary>Where hosts receive messages from other hosts.</summary>
public static class MessagesEndpoint
{
    /// <summary>
    /// The default prefix, for the receiver and the sender. Dispatch is below it: <c>/internal/messages/dispatch</c>. The path is no
    /// protection: require a permission for the endpoint, and do not publish it by a proxy.
    /// </summary>
    public const string DefaultPrefix = "/internal/messages";

    /// <summary>The address to send to at a host that receives at the default prefix. Has a slash at its end.</summary>
    /// <param name="host">Scheme and authority, optionally the base path under which the host is mounted.</param>
    /// <exception cref="ArgumentException">The address is relative, or has a query or a fragment.</exception>
    public static Uri AddressAt(Uri host)
    {
        Check.Null(host);
        if (!host.IsAbsoluteUri || host.Query.Length > 0 || host.Fragment.Length > 0)
        {
            throw new ArgumentException(
                $"The address of a host is absolute and has no query or fragment, not: {host.OriginalString}", nameof(host));
        }

        return new Uri($"{host.GetLeftPart(UriPartial.Path).TrimEnd('/')}{DefaultPrefix}/");
    }
}
