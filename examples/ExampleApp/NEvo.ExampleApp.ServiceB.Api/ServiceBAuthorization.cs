using Microsoft.AspNetCore.Authentication.JwtBearer;
using NEvo.Authorization;
using NEvo.ExampleApp.ServiceB.Api.ExampleDomain;

namespace Microsoft.Extensions.DependencyInjection;

public static class ServiceBAuthorization
{
    /// <summary>
    /// Service-to-service authorization: tokens of the identity host (<c>Authentication:Schemes:Bearer</c>), and one configured grant
    /// (<c>Authorization:LocalRoles</c>) for the calling service's own principal. A user token is authenticated, but holds nothing here.
    /// </summary>
    public static IServiceCollection AddServiceBAuthorization(this IServiceCollection services, IConfiguration configuration)
    {
        var bearer = configuration.GetSection("Authentication:Schemes:Bearer");
        if (string.IsNullOrEmpty(bearer["Authority"]) || !bearer.GetSection("ValidAudiences").GetChildren().Any())
            throw new InvalidOperationException($"Configure the identity host: {bearer.Path}:Authority and ValidAudiences.");

        services
            .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(JwtBearerDefaults.AuthenticationScheme, options => options.MapInboundClaims = false);

        services.AddNevoAuthorization(auth => auth
            .AddPermissionsFrom(typeof(ServiceBCommand).Assembly)
            .AddMessageAuthorization()
            .AddHttpIdentity()
            .UseLocalRoles(roles => roles.BindConfiguration(configuration.GetSection("Authorization:LocalRoles"))));
        return services;
    }
}
