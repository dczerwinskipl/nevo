using System.Globalization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;
using OpenIddict.Server;
using static OpenIddict.Server.OpenIddictServerEvents;

namespace NEvo.Iam.Identity.Protocol;

/// <summary>
/// Limits the request rate per remote address of the endpoints that authenticate clients. It is an OpenIddict event handler, so it
/// runs in the authentication middleware: after the middleware the host placed before it, such as forwarded headers, has
/// replaced a proxy's address with the client's.
/// </summary>
internal sealed class IamTokenRateLimiter : IOpenIddictServerHandler<ProcessRequestContext>, IDisposable
{
    private readonly PartitionedRateLimiter<HttpContext> _limiter;

    public IamTokenRateLimiter(IOptions<IamIdentityOptions> options)
    {
        var settings = options.Value;
        _limiter = PartitionedRateLimiter.Create<HttpContext, string>(context => RateLimitPartition.GetFixedWindowLimiter(
            context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = settings.TokenRequestLimit,
                Window = settings.TokenRequestWindow,
                QueueLimit = 0
            }));
    }

    public async ValueTask HandleAsync(ProcessRequestContext context)
    {
        if (context.EndpointType is not (OpenIddictServerEndpointType.Token or OpenIddictServerEndpointType.Introspection
                or OpenIddictServerEndpointType.Revocation)
            || context.Transaction.GetHttpRequest()?.HttpContext is not { } http)
        {
            return;
        }

        using var lease = await _limiter.AcquireAsync(http, 1, http.RequestAborted);
        if (lease.IsAcquired)
            return;

        http.Response.StatusCode = StatusCodes.Status429TooManyRequests;
        if (lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
            http.Response.Headers.RetryAfter = ((int)Math.Ceiling(retryAfter.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
        context.HandleRequest();
    }

    public void Dispose() => _limiter.Dispose();
}
