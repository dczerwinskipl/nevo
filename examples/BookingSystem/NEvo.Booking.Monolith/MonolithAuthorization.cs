using NEvo.Authorization;
using NEvo.Authorization.EntityFramework;
using NEvo.Booking.Availability;
using NEvo.Booking.Availability.Authorization;
using NEvo.Booking.Monolith.Iam;
using NEvo.Booking.Reservations;
using NEvo.Booking.Reservations.Authorization;
using NEvo.Booking.RoomManagement;
using NEvo.Booking.RoomManagement.Authorization;

namespace NEvo.Booking.Monolith;

/// <summary>
/// Embedded IAM: who calls comes from a token of the identity host, what the caller may do from this host's own IAM database,
/// managed at <c>/api/iam</c>.
/// </summary>
internal static class MonolithAuthorization
{
    public static IServiceCollection AddMonolithAuthorization(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddBookingIdentityAuthentication(configuration);

        services.AddNevoAuthorization(auth => auth
            .AddRoomManagementPermissions()
            .AddAvailabilityPermissions()
            .AddReservationsPermissions()
            .AddEntityFrameworkQueries()
            .AddMessageAuthorization()
            .AddHttpIdentity()
            .UseNevoIam());

        // The role templates, from the permissions of the modules. The administrator is the system role iam-administrator of
        // NEvo.Iam, which holds the IAM management permissions and nothing of the business.
        var database = new IamDatabase(configuration);
        services.AddSingleton(database);
        services.AddNevoIam(configuration, iam => iam
            .UseDbContext(database.Configure)
            .AddRoleTemplate("hotel-manager", "Hotel manager", role => role
                .Grants<ReadRooms>().Grants<ManageRooms>().Grants<ManageHotels>()
                .Grants<ReadAvailability>().Grants<ManageMaintenance>()
                .Grants<ReadReservations>().Grants<ManageReservations>())
            .AddRoleTemplate("reception", "Reception", role => role
                .Grants<ReadRooms>().Grants<ReadAvailability>().Grants<ReadReservations>().Grants<ManageReservations>())
            .AddRoleTemplate("maintenance-planner", "Maintenance planner", role => role
                .Grants<ReadRooms>().Grants<ReadAvailability>().Grants<ManageMaintenance>()));

        return services;
    }
}
