using NEvo.Authorization;
using NEvo.Authorization.EntityFramework;

namespace NEvo.Booking.Availability.Service;

/// <summary>What another service needs to use <c>/dispatch</c> of this one. No user role grants it.</summary>
public sealed class CallAvailability : IPermissionDefinition
{
    public static PermissionDescriptor Descriptor { get; } =
        Permission.Define("availability.call", "Call Availability from another service").InGroup("services");
}

/// <summary>
/// What the caller may do: users have roles assigned in configuration (<c>Authorization:LocalRoles:Assignments</c>), other
/// services have grants (<c>Authorization:LocalRoles:Grants</c>).
/// </summary>
internal static class ServiceAuthorization
{
    public static IServiceCollection AddServiceAuthorization(this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        services.AddBookingAuthentication(configuration, environment);
        services.AddNevoAuthorization(auth => auth
            .AddAvailabilityPermissions()
            .AddPermission<CallAvailability>()
            .AddEntityFrameworkQueries()
            .AddMessageAuthorization()
            .AddHttpIdentity()
            .UseLocalRoles(roles =>
            {
                roles.Role("hotel-manager").Grants<ReadAvailability>().Grants<ManageMaintenance>();
                roles.Role("reception").Grants<ReadAvailability>();
                roles.Role("maintenance-planner").Grants<ReadAvailability>().Grants<ManageMaintenance>();
                roles.BindConfiguration(configuration.GetSection("Authorization:LocalRoles"));
            }));

        return services;
    }
}
