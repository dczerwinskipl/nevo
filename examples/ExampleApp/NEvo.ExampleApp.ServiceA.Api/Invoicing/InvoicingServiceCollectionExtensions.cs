using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.Net.Http.Headers;
using NEvo.Audit.Internal;
using NEvo.Authorization;
using NEvo.ExampleApp.ServiceA.Api.Iam;
using NEvo.ExampleApp.ServiceA.Api.Invoicing;
using NEvo.Messaging.Handling;

namespace Microsoft.Extensions.DependencyInjection;

public static class InvoicingServiceCollectionExtensions
{
    /// <summary>The configuration key that selects the reference composition. The handlers are identical in every mode.</summary>
    public const string ModeKey = "Authorization:Mode";

    /// <summary>Roles come from validated token claims: <c>role</c> values like <c>accountant;company=a,b</c>.</summary>
    public const string ClaimsRolesMode = "claims-roles";

    /// <summary>Roles are assigned to the token's <c>sub</c> from configuration (<c>Authorization:LocalRoles</c>); role claims are ignored.</summary>
    public const string LocalRolesMode = "local-roles";

    /// <summary>Roles and grants are managed in this host's own IAM database (NEvo.Iam) through <c>/iam</c>; the token only says who calls.</summary>
    public const string EmbeddedIamMode = "embedded-iam";

    /// <summary>
    /// The authentication scheme of the NEvo.Iam.Identity host, configured in <c>Authentication:Schemes:NevoIdentity</c>
    /// (<c>Authority</c>, <c>ValidAudiences</c>). Its tokens carry <c>sub</c>, <c>principal_kind</c> and, after MFA, <c>amr</c>; never roles.
    /// </summary>
    public const string IdentityScheme = "NevoIdentity";

    private const string ForwardingScheme = "TrustedIssuers";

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
    /// <para><c>claims-roles</c> and <c>local-roles</c>: in Development the issuer is this host's own <c>dotnet user-jwts</c> signing key (the
    /// <c>Authentication:Schemes:Bearer</c> section). Outside Development the host must name an external trusted issuer (<c>Authority</c> and
    /// <c>ValidAudiences</c> of the same section) and must not carry a development signing key. Role claims are trusted only because the host
    /// validated the issuer's signature; headers and request data never supply roles.</para>
    /// <para><c>embedded-iam</c>: the only issuer is the NEvo.Iam.Identity host (<see cref="IdentityScheme"/>). <c>local-roles</c> accepts it
    /// in addition when its <c>Authority</c> is configured.</para>
    /// </remarks>
    public static IServiceCollection AddInvoicingAuthorization(this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        var mode = configuration[ModeKey];
        if (mode is not (ClaimsRolesMode or LocalRolesMode or EmbeddedIamMode))
            throw new InvalidOperationException(
                $"'{ModeKey}' must be '{ClaimsRolesMode}', '{LocalRolesMode}' or '{EmbeddedIamMode}' (found '{mode ?? "<not set>"}').");

        AddTrustedIssuers(services, configuration, environment, mode);

        services.AddNevoAuthorization(auth =>
        {
            auth
                .AddPermissionsFrom(typeof(ReadInvoices).Assembly)
                .AddScopeBindings<InvoiceBindings>()
                .AddEntityFrameworkQueries()
                .AddMessageAuthorization()
                .AddHttpIdentity();

            // The only difference between the modes: where the access of the caller comes from.
            if (mode == EmbeddedIamMode)
                auth.UseNevoIam();
            else
                auth.UseLocalRoles(roles =>
                {
                    AccountantRole(roles.Role("accountant"));
                    if (mode == ClaimsRolesMode)
                        roles.AssignFromScopedClaim("role");
                    else
                        roles.BindConfiguration(configuration.GetSection("Authorization:LocalRoles"));
                });
        });

        if (mode == EmbeddedIamMode)
        {
            services.AddNevoIam(configuration, iam => iam
                .UseDbContext(options => IamDatabase.Configure(options, configuration.GetConnectionString(IamDatabase.ConnectionName)))
                .AddRoleTemplate("accountant", "Accountant", AccountantRole));
            services.AddHealthChecks().AddCheck<NevoAuditHealthCheck>(NevoAuditHealthCheck.Name);
        }

        return services;
    }

    private static void AccountantRole(LocalRoleBuilder role)
        => role.Grants<ReadInvoices>().Grants<CreateInvoices>().Grants<UpdateInvoices>().Grants<ApproveInvoices>();   // no delete

    private static void AddTrustedIssuers(IServiceCollection services, IConfiguration configuration, IHostEnvironment environment, string mode)
    {
        var identity = configuration.GetSection($"Authentication:Schemes:{IdentityScheme}");
        var identityAuthority = identity["Authority"];
        if (mode == EmbeddedIamMode)
        {
            if (string.IsNullOrEmpty(identityAuthority) || !identity.GetSection("ValidAudiences").GetChildren().Any())
                throw new InvalidOperationException($"'{EmbeddedIamMode}' needs the identity host: {identity.Path}:Authority and ValidAudiences.");

            services.AddAuthentication(IdentityScheme).AddJwtBearer(IdentityScheme, KeepClaims);
            return;
        }

        var bearer = configuration.GetSection("Authentication:Schemes:Bearer");
        if (!environment.IsDevelopment())
        {
            if (string.IsNullOrEmpty(bearer["Authority"]) || !bearer.GetSection("ValidAudiences").GetChildren().Any())
                throw new InvalidOperationException("Outside Development configure the external trusted issuer: Authentication:Schemes:Bearer:Authority and ValidAudiences.");
            if (bearer.GetSection("SigningKeys").GetChildren().Any())
                throw new InvalidOperationException("A development signing key (dotnet user-jwts) is configured outside Development.");
        }

        if (mode != LocalRolesMode || string.IsNullOrEmpty(identityAuthority))
        {
            services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(JwtBearerDefaults.AuthenticationScheme, KeepClaims);
            return;
        }

        // Two issuers: the token's own (still unverified) issuer only selects the scheme, which then validates the token completely.
        services.AddAuthentication(ForwardingScheme)
            .AddPolicyScheme(ForwardingScheme, null, options => options.ForwardDefaultSelector = context =>
                IssuerOf(context.Request.Headers[HeaderNames.Authorization].ToString()) == identityAuthority.TrimEnd('/')
                    ? IdentityScheme
                    : JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(JwtBearerDefaults.AuthenticationScheme, KeepClaims)
            .AddJwtBearer(IdentityScheme, KeepClaims);
    }

    // 'sub', 'principal_kind', 'role' and 'amr' stay as issued.
    private static void KeepClaims(JwtBearerOptions options) => options.MapInboundClaims = false;

    private static string? IssuerOf(string authorization)
    {
        const string prefix = "Bearer ";
        if (!authorization.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            return null;

        try
        {
            return new JsonWebTokenHandler().ReadJsonWebToken(authorization[prefix.Length..].Trim()).Issuer.TrimEnd('/');
        }
        catch (ArgumentException)
        {
            return null;   // malformed: the default scheme rejects it
        }
    }
}
