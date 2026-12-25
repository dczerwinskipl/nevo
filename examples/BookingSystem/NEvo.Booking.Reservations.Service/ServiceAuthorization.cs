using NEvo.Authorization;
using NEvo.Authorization.EntityFramework;

namespace NEvo.Booking.Reservations.Service;

/// <summary>What a user may do, by the roles assigned in configuration (<c>Authorization:LocalRoles:Assignments</c>).</summary>
internal static class ServiceAuthorization
{
    public static IServiceCollection AddServiceAuthorization(this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        services.AddBookingAuthentication(configuration, environment);
        services.AddNevoAuthorization(auth => auth
            .AddReservationsPermissions()
            .AddEntityFrameworkQueries()
            .AddMessageAuthorization()
            .AddHttpIdentity()
            .UseLocalRoles(roles =>
            {
                roles.Role("hotel-manager").Grants<ReadReservations>().Grants<ManageReservations>();
                roles.Role("reception").Grants<ReadReservations>().Grants<ManageReservations>();
                // It plans maintenance and has no business with reservations; the role is known so that its assignment is valid.
                roles.Role("maintenance-planner");
                roles.BindConfiguration(configuration.GetSection("Authorization:LocalRoles"));
            }));

        return services;
    }
}
