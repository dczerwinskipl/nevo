using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NEvo.Authorization;
using NEvo.Core;
using NEvo.Web.Authorization;

namespace Microsoft.Extensions.DependencyInjection;

public static class HttpIdentityServiceCollectionExtensions
{
    /// <summary>Registers <c>IHttpContextAccessor</c>, the HTTP identity source (priority 300) and the permission policy adapter.</summary>
    public static NevoAuthorizationBuilder AddHttpIdentity(this NevoAuthorizationBuilder builder, Action<HttpIdentityOptions>? configure = null)
    {
        Check.Null(builder);
        var services = builder.Services;

        services.AddHttpContextAccessor();
        var options = services.AddOptions<HttpIdentityOptions>();
        if (configure is not null)
            options.Configure(configure);

        services.AddAuthorization();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IExecutionIdentitySource, HttpExecutionIdentitySource>());
        DecoratePolicyProvider(services);
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IAuthorizationHandler, PermissionRequirementHandler>());
        return builder;
    }

    /// <summary>
    /// Wraps whichever <see cref="IAuthorizationPolicyProvider"/> is registered (ASP.NET Core's default, or a host's own)
    /// so non-permission policy names keep resolving exactly as before.
    /// </summary>
    private static void DecoratePolicyProvider(IServiceCollection services)
    {
        var inner = services.LastOrDefault(d => d.ServiceType == typeof(IAuthorizationPolicyProvider) && !d.IsKeyedService);
        if (inner is null)
            return;

        services.Remove(inner);
        services.Add(ServiceDescriptor.Describe(typeof(IAuthorizationPolicyProvider), sp =>
        {
            var wrapped = (IAuthorizationPolicyProvider)(inner.ImplementationInstance
                ?? (inner.ImplementationFactory is { } factory
                    ? factory(sp)
                    : ActivatorUtilities.CreateInstance(sp, inner.ImplementationType!)));
            return new PermissionPolicyProvider(wrapped);
        }, inner.Lifetime));
    }
}
