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
        // Replaces the default provider; non-permission policy names fall back to it.
        services.Replace(ServiceDescriptor.Singleton<IAuthorizationPolicyProvider, PermissionPolicyProvider>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IAuthorizationHandler, PermissionRequirementHandler>());
        return builder;
    }
}
