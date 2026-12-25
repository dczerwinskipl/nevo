using NEvo.Authorization;
using NEvo.Authorization.EntityFramework;
using NEvo.Booking.Availability;
using NEvo.Booking.Reservations;
using NEvo.Booking.RoomManagement;

namespace NEvo.Booking.Monolith;

/// <summary>
/// Who calls comes from a bearer token, what the caller may do from roles assigned in configuration
/// (<c>Authorization:LocalRoles</c>). Embedded IAM replaces this later.
/// </summary>
internal static class MonolithAuthorization
{
    public static IServiceCollection AddMonolithAuthorization(this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        services.AddBookingAuthentication(configuration, environment);

        services.AddNevoAuthorization(auth => auth
            .AddRoomManagementPermissions()
            .AddAvailabilityPermissions()
            .AddReservationsPermissions()
            .AddEntityFrameworkQueries()
            .AddMessageAuthorization()
            .AddHttpIdentity()
            .UseLocalRoles(roles =>
            {
                roles.Role("hotel-manager").Grants<ReadRooms>().Grants<ManageRooms>()
                    .Grants<ReadAvailability>().Grants<ManageMaintenance>()
                    .Grants<ReadReservations>().Grants<ManageReservations>();
                roles.Role("reception").Grants<ReadRooms>().Grants<ReadAvailability>()
                    .Grants<ReadReservations>().Grants<ManageReservations>();
                roles.Role("maintenance-planner").Grants<ReadRooms>().Grants<ReadAvailability>().Grants<ManageMaintenance>();
                roles.BindConfiguration(configuration.GetSection("Authorization:LocalRoles"));
            }));

        return services;
    }
}
