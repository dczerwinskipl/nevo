using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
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
/// Opens the <see cref="IamProtocolScope"/> around the OpenIddict endpoints. It wraps authentication: OpenIddict rejects invalid
/// requests, and handles introspection and revocation entirely, inside the authentication middleware, where an endpoint filter
/// would not reach.
/// </summary>
internal sealed class IamProtocolMiddleware(IamIdentityRegistration registration)
{
    private static readonly string[] Endpoints =
    [
        IamIdentityEndpoints.Authorization, IamIdentityEndpoints.Token, IamIdentityEndpoints.Logout,
        IamIdentityEndpoints.Introspection, IamIdentityEndpoints.Revocation
    ];

    public async Task InvokeAsync(HttpContext context, RequestDelegate next)
    {
        if (!registration.EndpointsMapped || !Array.Exists(Endpoints, e => IamIdentityEndpoints.Is(context.Request.Path, e)))
        {
            await next(context);
            return;
        }

        using (IamProtocolScope.Begin())
            await next(context);
    }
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
