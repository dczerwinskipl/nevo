using NEvo.Authorization;
using NEvo.Authorization.EntityFramework;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using NEvo.Booking.Availability;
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
        var bearer = configuration.GetSection("Authentication:Schemes:Bearer");
        if (!environment.IsDevelopment())
        {
            if (string.IsNullOrEmpty(bearer["Authority"]) || !bearer.GetSection("ValidAudiences").GetChildren().Any())
                throw new InvalidOperationException("Outside Development configure the trusted issuer: Authentication:Schemes:Bearer:Authority and ValidAudiences.");
            if (bearer.GetSection("SigningKeys").GetChildren().Any())
                throw new InvalidOperationException("A development signing key (dotnet user-jwts) is configured outside Development.");
        }

        // 'sub' and 'principal_kind' stay as issued.
        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(o => o.MapInboundClaims = false);
        services.AddAuthorization();

        services.AddNevoAuthorization(auth => auth
            .AddRoomManagementPermissions()
            .AddAvailabilityPermissions()
            .AddEntityFrameworkQueries()
            .AddMessageAuthorization()
            .AddHttpIdentity()
            .UseLocalRoles(roles =>
            {
                roles.Role("hotel-manager").Grants<ReadRooms>().Grants<ManageRooms>()
                    .Grants<ReadAvailability>().Grants<ManageMaintenance>();
                roles.Role("reception").Grants<ReadRooms>().Grants<ReadAvailability>();
                roles.Role("maintenance-planner").Grants<ReadRooms>().Grants<ReadAvailability>().Grants<ManageMaintenance>();
                roles.BindConfiguration(configuration.GetSection("Authorization:LocalRoles"));
            }));

        return services;
    }
}
