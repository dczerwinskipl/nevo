using Microsoft.OpenApi;

namespace Microsoft.Extensions.DependencyInjection;

public static class SwaggerSignIn
{
    /// <summary>Lets the Swagger UI obtain a user token from the identity host, as its public client <c>web</c>.</summary>
    public static IServiceCollection AddIdentitySignIn(this IServiceCollection services, IConfiguration configuration)
    {
        var authority = configuration[$"Authentication:Schemes:{InvoicingServiceCollectionExtensions.IdentityScheme}:Authority"]!.TrimEnd('/');
        services.AddSwaggerGen(setup =>
        {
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
        return services;
    }
}
