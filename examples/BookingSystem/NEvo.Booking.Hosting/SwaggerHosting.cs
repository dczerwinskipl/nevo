using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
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

    /// <summary>
    /// In Development only: Swagger at <c>/api/swagger</c>, with a root redirect for the services.
    /// </summary>
    public static WebApplication UseBookingSwagger(this WebApplication app, bool redirectRoot = true)
    {
        if (!app.Environment.IsDevelopment())
            return app;

        app.UseSwagger(options => options.RouteTemplate = "api/swagger/{documentName}/swagger.json");
        app.UseSwaggerUI(options =>
        {
            options.SwaggerEndpoint("/api/swagger/v1/swagger.json", "v1");
            options.RoutePrefix = "api/swagger";
            options.OAuthClientId("web");
            options.OAuthUsePkce();
        });
        if (redirectRoot)
            app.MapGet("/", () => Results.Redirect("api/swagger")).ExcludeFromDescription();
        return app;
    }
}
