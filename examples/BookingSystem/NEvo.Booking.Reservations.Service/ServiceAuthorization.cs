using NEvo.Authorization;
using NEvo.Authorization.EntityFramework;
using NEvo.Booking.Reservations;
using NEvo.Booking.Reservations.Authorization;

namespace NEvo.Booking.Reservations.Service;

/// <summary>What a user may do, by the roles from the token or from configuration (<c>Authorization:Mode</c>).</summary>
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
                // It assigns roles in the other setup and gets no business access; known, so that its assignment is valid.
                roles.Role("iam-administrator");
                roles.AssignBookingRoles(configuration);
            }));

        return services;
    }
}
