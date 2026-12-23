using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;
using NEvo.Iam.Guards;

namespace NEvo.Iam.Identity.Protocol;

/// <summary>The protocol endpoint paths.</summary>
internal static class IamIdentityEndpoints
{
    public const string Authorization = "/connect/authorize";
    public const string Token = "/connect/token";
    public const string Logout = "/connect/logout";
    public const string Introspection = "/connect/introspect";
    public const string Revocation = "/connect/revoke";

    public static bool Is(PathString path, string endpoint)
        => path.Value is { } value && string.Equals(value.TrimEnd('/'), endpoint, StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// Opens the <see cref="IamProtocolScope"/> around the OpenIddict endpoints and limits the request rate of the endpoints that
/// authenticate clients. It runs before authentication: OpenIddict rejects invalid requests, and handles introspection and
/// revocation entirely, inside the authentication middleware, where an endpoint filter would not reach.
/// </summary>
internal sealed class IamProtocolMiddleware : IDisposable
{
    private readonly IamIdentityRegistration _registration;
    private readonly PartitionedRateLimiter<HttpContext> _limiter;

    public IamProtocolMiddleware(IamIdentityRegistration registration, IOptions<IamIdentityOptions> options)
    {
        _registration = registration;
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

    public async Task InvokeAsync(HttpContext context, RequestDelegate next)
    {
        var path = context.Request.Path;
        var authenticatesClient = IamIdentityEndpoints.Is(path, IamIdentityEndpoints.Token)
                                  || IamIdentityEndpoints.Is(path, IamIdentityEndpoints.Introspection)
                                  || IamIdentityEndpoints.Is(path, IamIdentityEndpoints.Revocation);
        var protocol = authenticatesClient
                       || IamIdentityEndpoints.Is(path, IamIdentityEndpoints.Authorization)
                       || IamIdentityEndpoints.Is(path, IamIdentityEndpoints.Logout);

        if (!protocol || !_registration.EndpointsMapped)
        {
            await next(context);
            return;
        }

        using var lease = authenticatesClient ? await _limiter.AcquireAsync(context, 1, context.RequestAborted) : null;
        if (lease is { IsAcquired: false })
        {
            context.Response.StatusCode = StatusCodes.Status429TooManyRequests;
            if (lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
                context.Response.Headers.RetryAfter = ((int)Math.Ceiling(retryAfter.TotalSeconds)).ToString(System.Globalization.CultureInfo.InvariantCulture);
            return;
        }

        using (IamProtocolScope.Begin())
            await next(context);
    }

    public void Dispose() => _limiter.Dispose();
}

internal sealed class IamProtocolStartupFilter(IamProtocolMiddleware middleware) : IStartupFilter
{
    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next)
        => app =>
        {
            app.Use(following => context => middleware.InvokeAsync(context, following));
            next(app);
        };
}
