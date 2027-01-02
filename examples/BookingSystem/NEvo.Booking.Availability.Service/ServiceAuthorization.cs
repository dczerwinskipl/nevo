using NEvo.Authorization;
using NEvo.Authorization.EntityFramework;
using NEvo.Booking.Availability.Authorization;
using NEvo.Booking.Availability.Service.Authorization;

namespace NEvo.Booking.Availability.Service;

/// <summary>
/// What the caller may do. The roles of users come from their token or from configuration (<c>Authorization:Mode</c>); other
/// services have configured grants (<c>Authorization:LocalRoles:Grants</c>).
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
                // It assigns roles in the other setup and gets no business access; known, so that its assignment is valid.
                roles.Role("iam-administrator");
                roles.AssignBookingRoles(configuration);
            }));

        return services;
    }
}
