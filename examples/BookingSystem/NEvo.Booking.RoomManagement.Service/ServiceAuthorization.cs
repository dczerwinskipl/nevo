using NEvo.Authorization;
using NEvo.Authorization.EntityFramework;

namespace NEvo.Booking.RoomManagement.Service;

/// <summary>What another service needs to use <c>/dispatch</c> of this one. No user role grants it.</summary>
public sealed class CallRoomManagement : IPermissionDefinition
{
    public static PermissionDescriptor Descriptor { get; } =
        Permission.Define("rooms.call", "Call RoomManagement from another service").InGroup("services");
}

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
            .AddRoomManagementPermissions()
            .AddPermission<CallRoomManagement>()
            .AddEntityFrameworkQueries()
            .AddMessageAuthorization()
            .AddHttpIdentity()
            .UseLocalRoles(roles =>
            {
                roles.Role("hotel-manager").Grants<ReadRooms>().Grants<ManageRooms>().Grants<ManageHotels>();
                roles.Role("reception").Grants<ReadRooms>();
                roles.Role("maintenance-planner").Grants<ReadRooms>();
                // It assigns roles in the other setup and gets no business access; known, so that its assignment is valid.
                roles.Role("iam-administrator");
                roles.AssignBookingRoles(configuration);
            }));

        return services;
    }
}
