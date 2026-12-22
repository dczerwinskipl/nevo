using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NEvo.Authorization;
using NEvo.Core;
using NEvo.Web.Authorization;
using NEvo.Authorization.Extensibility;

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

        // The original registration moves to a keyed slot, so the container still creates and disposes it.
        var key = new object();
        services.Remove(inner);
        if (inner.ImplementationInstance is { } instance)
            services.Add(ServiceDescriptor.KeyedSingleton(typeof(IAuthorizationPolicyProvider), key, instance));
        else if (inner.ImplementationFactory is { } factory)
            services.Add(ServiceDescriptor.DescribeKeyed(typeof(IAuthorizationPolicyProvider), key, (sp, _) => factory(sp), inner.Lifetime));
        else
            services.Add(ServiceDescriptor.DescribeKeyed(typeof(IAuthorizationPolicyProvider), key, inner.ImplementationType!, inner.Lifetime));

        services.Add(ServiceDescriptor.Describe(
            typeof(IAuthorizationPolicyProvider),
            sp => new PermissionPolicyProvider(sp.GetRequiredKeyedService<IAuthorizationPolicyProvider>(key)),
            inner.Lifetime));
    }
}
