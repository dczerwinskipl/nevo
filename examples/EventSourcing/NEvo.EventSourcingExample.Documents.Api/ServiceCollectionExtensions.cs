using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NEvo.Authorization;
using NEvo.EventSourcingExample.Documents.Api.Authorization;
using NEvo.EventSourcingExample.Documents.Api.Domain;
using NEvo.Messaging.Handling;

namespace NEvo.EventSourcingExample.Documents.Api;

public static class ServiceCollectionExtensions
{
    /// <summary>The configuration key that selects the authorization composition. The domain code is identical in both modes.</summary>
    public const string ModeKey = "Authorization:Mode";

    /// <summary>The <c>role</c> claim of a validated token names a role (<c>approver</c>).</summary>
    public const string ClaimsRolesMode = "claims-roles";

    /// <summary>Roles are assigned to the token's <c>sub</c> from configuration (<c>Authorization:LocalRoles</c>); role claims are ignored.</summary>
    public const string LocalRolesMode = "local-roles";

    /// <summary>Registers the Documents example's application-specific handlers and its integration event mapper.</summary>
    public static IServiceCollection AddDocumentsDomain(this IServiceCollection serviceCollection)
    {
        serviceCollection.AddIntegrationEventMapper<Document, DocumentEventMapper>();
        serviceCollection.Configure<MessageHandlerExtractorConfiguration>(options =>
        {
            options.Handlers.Add(typeof(GetDocumentQueryHandler));
        });

        return serviceCollection;
    }

    /// <summary>
    /// Wires JWT bearer authentication and message-level permission enforcement for <c>ApproveDocument</c>.
    /// In Development the issuer is this host's own <c>dotnet user-jwts</c> signing key; outside Development an external trusted
    /// issuer must be configured (<c>Authentication:Schemes:Bearer:Authority</c> and <c>ValidAudiences</c>). Role claims are trusted
    /// only because the host validated the issuer's signature.
    /// </summary>
    public static IServiceCollection AddDocumentsAuthorization(this IServiceCollection serviceCollection, IConfiguration configuration, IHostEnvironment environment)
    {
        var mode = configuration[ModeKey];
        if (mode is not (ClaimsRolesMode or LocalRolesMode))
            throw new InvalidOperationException($"'{ModeKey}' must be '{ClaimsRolesMode}' or '{LocalRolesMode}' (found '{mode ?? "<not set>"}').");

        var bearer = configuration.GetSection("Authentication:Schemes:Bearer");
        if (!environment.IsDevelopment())
        {
            if (string.IsNullOrEmpty(bearer["Authority"]) || !bearer.GetSection("ValidAudiences").GetChildren().Any())
                throw new InvalidOperationException("Outside Development configure the external trusted issuer: Authentication:Schemes:Bearer:Authority and ValidAudiences.");
            if (bearer.GetSection("SigningKeys").GetChildren().Any())
                throw new InvalidOperationException("A development signing key (dotnet user-jwts) is configured outside Development.");
        }

        serviceCollection
            .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(JwtBearerDefaults.AuthenticationScheme, options => options.MapInboundClaims = false);   // 'sub' and 'role' stay as issued

        serviceCollection.AddNevoAuthorization(auth => auth
            .AddPermission<ApproveDocuments>()
            .AddMessageAuthorization()
            .AddHttpIdentity()
            .UseLocalRoles(roles =>
            {
                roles.Role("approver").Grants<ApproveDocuments>();

                if (mode == ClaimsRolesMode)
                    roles.AssignFromClaim("role");
                else
                    roles.BindConfiguration(configuration.GetSection("Authorization:LocalRoles"));
            }));

        return serviceCollection;
    }
}
