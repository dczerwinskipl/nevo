using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.OpenApi;

namespace Microsoft.Extensions.DependencyInjection;

public static class BookingSwaggerHosting
{
    // The scheme of the identity host, as the other examples name it.
    private const string AuthorityKey = "Authentication:Schemes:NevoIdentity:Authority";

    /// <summary>
    /// Swagger with sign-in: a bearer token can always be pasted; when the host names an identity host, the UI can also sign in there
    /// (authorization code with PKCE, client <c>web</c>).
    /// </summary>
    public static IServiceCollection AddBookingSwagger(this IServiceCollection services, IConfiguration configuration, string title)
    {
        var authority = configuration[AuthorityKey]?.TrimEnd('/');
        services.AddEndpointsApiExplorer();
        return services.AddSwaggerGen(setup =>
        {
            setup.SwaggerDoc("v1", new() { Title = title, Version = "v1" });
            setup.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
            {
                Type = SecuritySchemeType.Http,
                Scheme = "bearer",
                BearerFormat = "JWT"
            });
            setup.AddSecurityRequirement(document => new OpenApiSecurityRequirement
            {
                { new OpenApiSecuritySchemeReference("Bearer", document), [] }
            });

            if (string.IsNullOrEmpty(authority))
                return;

            setup.AddSecurityDefinition("Identity", new OpenApiSecurityScheme
            {
                Type = SecuritySchemeType.OAuth2,
                Flows = new OpenApiOAuthFlows
                {
                    AuthorizationCode = new OpenApiOAuthFlow
                    {
                        AuthorizationUrl = new Uri($"{authority}/connect/authorize"),
                        TokenUrl = new Uri($"{authority}/connect/token"),
                        Scopes = new Dictionary<string, string>()
                    }
                }
            });
            setup.AddSecurityRequirement(document => new OpenApiSecurityRequirement
            {
                { new OpenApiSecuritySchemeReference("Identity", document), [] }
            });
        });
    }

    public static WebApplication UseBookingSwagger(this WebApplication app)
    {
        app.UseSwagger();
        app.UseSwaggerUI(options =>
        {
            options.SwaggerEndpoint("/swagger/v1/swagger.json", "v1");
            options.RoutePrefix = string.Empty;
            options.OAuthClientId("web");
            options.OAuthUsePkce();
        });
        return app;
    }
}
