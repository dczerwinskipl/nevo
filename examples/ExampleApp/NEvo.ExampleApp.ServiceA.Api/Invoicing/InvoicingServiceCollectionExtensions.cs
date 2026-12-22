using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using NEvo.Authorization;
using NEvo.ExampleApp.ServiceA.Api.Invoicing;
using NEvo.Messaging.Handling;

namespace Microsoft.Extensions.DependencyInjection;

public static class InvoicingServiceCollectionExtensions
{
    /// <summary>The configuration key that selects the reference composition. The handlers are identical in both modes.</summary>
    public const string ModeKey = "Authorization:Mode";

    /// <summary>Roles come from validated token claims: <c>role</c> values like <c>accountant;company=a,b</c>.</summary>
    public const string ClaimsRolesMode = "claims-roles";

    /// <summary>Roles are assigned to the token's <c>sub</c> from configuration (<c>Authorization:LocalRoles</c>); role claims are ignored.</summary>
    public const string LocalRolesMode = "local-roles";

    /// <summary>Registers the invoice handlers.</summary>
    public static IServiceCollection AddInvoicingDomain(this IServiceCollection services)
    {
        services.Configure<MessageHandlerExtractorConfiguration>(options =>
        {
            options.Handlers.Add(typeof(CreateInvoiceHandler));
            options.Handlers.Add(typeof(ChangeInvoiceAmountHandler));
            options.Handlers.Add(typeof(MoveInvoiceHandler));
            options.Handlers.Add(typeof(ApproveInvoiceHandler));
            options.Handlers.Add(typeof(DeleteInvoiceHandler));
            options.Handlers.Add(typeof(GetInvoicesHandler));
            options.Handlers.Add(typeof(GetInvoiceHandler));
        });
        return services;
    }

    /// <summary>
    /// Registers JWT bearer authentication and the authorization composition selected by <see cref="ModeKey"/>.
    /// </summary>
    /// <remarks>
    /// In Development the issuer is this host's own <c>dotnet user-jwts</c> signing key (the <c>Authentication:Schemes:Bearer</c> section).
    /// Outside Development the host must name an external trusted issuer (<c>Authority</c> and <c>ValidAudiences</c> of the same section)
    /// and must not carry a development signing key. Role claims are trusted only because the host validated the issuer's signature;
    /// headers and request data never supply roles.
    /// </remarks>
    public static IServiceCollection AddInvoicingAuthorization(this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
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

        services
            .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(JwtBearerDefaults.AuthenticationScheme, options => options.MapInboundClaims = false);   // 'sub' and 'role' stay as issued

        services.AddNevoAuthorization(auth => auth
            .AddPermissionsFrom(typeof(ReadInvoices).Assembly)
            .AddScopeBindings<InvoiceBindings>()
            .AddEntityFrameworkQueries()
            .AddMessageAuthorization()
            .AddHttpIdentity()
            .UseLocalRoles(roles =>
            {
                roles.Role("accountant")
                    .Grants<ReadInvoices>().Grants<CreateInvoices>().Grants<UpdateInvoices>().Grants<ApproveInvoices>();   // no delete

                if (mode == ClaimsRolesMode)
                    roles.AssignFromScopedClaim("role");
                else
                    roles.BindConfiguration(configuration.GetSection("Authorization:LocalRoles"));
            }));

        return services;
    }
}
