using Microsoft.Extensions.Configuration;
using NEvo.Authorization;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>Where a service takes the roles of its callers from. The roles themselves and the handlers are the same in both modes.</summary>
public static class BookingRoleSources
{
    public const string ModeKey = "Authorization:Mode";

    /// <summary>
    /// Roles come from the validated token: <c>role</c> values such as <c>reception;hotel=&lt;id&gt;,&lt;id&gt;</c>. Configured
    /// assignments are not read.
    /// </summary>
    public const string ClaimsRoles = "claims-roles";

    /// <summary>Roles are assigned to the token's <c>sub</c> in <c>Authorization:LocalRoles:Assignments</c>; role claims are ignored.</summary>
    public const string LocalRoles = "local-roles";

    private const string ConfigurationKey = "Authorization:LocalRoles";

    /// <summary>
    /// Assigns the roles as <see cref="ModeKey"/> says. In both modes the permissions of other services are configured grants
    /// (<c>Authorization:LocalRoles:Grants</c>) to their principals.
    /// </summary>
    public static LocalRolesBuilder AssignBookingRoles(this LocalRolesBuilder roles, IConfiguration configuration)
    {
        switch (configuration[ModeKey])
        {
            case LocalRoles:
                roles.BindConfiguration(configuration.GetSection(ConfigurationKey));
                break;
            case ClaimsRoles:
                roles.AssignFromScopedClaim("role");
                foreach (var grant in configuration.GetSection($"{ConfigurationKey}:Grants").GetChildren())
                {
                    var principal = Principal.ParseKey(grant["Principal"] ?? "");
                    if (principal.Kind == PrincipalKind.Service)
                        roles.Grant(principal, PermissionId.Parse(grant["Permission"] ?? ""));
                }

                break;
            default:
                throw new InvalidOperationException(
                    $"'{ModeKey}' must be '{ClaimsRoles}' or '{LocalRoles}' (found '{configuration[ModeKey] ?? "<not set>"}').");
        }

        return roles;
    }
}
