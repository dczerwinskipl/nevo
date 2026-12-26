using Microsoft.AspNetCore.Routing;
using NEvo.Authorization;
using NEvo.Web.Authorization;

namespace Microsoft.AspNetCore.Builder;

public static class PermissionEndpointExtensions
{
    /// <summary>Requires <typeparamref name="TPermission"/> (policy <c>nevo:perm:&lt;id&gt;</c>). Complements message-level checks.</summary>
    public static RouteHandlerBuilder RequirePermission<TPermission>(this RouteHandlerBuilder builder)
        where TPermission : IPermissionDefinition
        => builder.RequireAuthorization(PermissionPolicyNames.For(TPermission.Descriptor.Id));

    public static RouteGroupBuilder RequirePermission<TPermission>(this RouteGroupBuilder builder)
        where TPermission : IPermissionDefinition
        => builder.RequireAuthorization(PermissionPolicyNames.For(TPermission.Descriptor.Id));
}
