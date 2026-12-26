using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.Net.Http.Headers;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>Who calls comes from a bearer token. Every scheme validates the token completely.</summary>
public static class BookingBearerAuthentication
{
    /// <summary>
    /// The scheme of the identity host (<c>Authentication:Schemes:NevoIdentity</c>: <c>Authority</c>, <c>ValidAudiences</c>). Its
    /// tokens say who calls (<c>sub</c>, <c>principal_kind</c>, after a second factor <c>amr</c>) and never carry roles.
    /// </summary>
    public const string IdentityScheme = "NevoIdentity";

    private const string ForwardingScheme = "TrustedIssuers";

    /// <summary>
    /// The authentication of a service: the tokens of the users' issuer (<c>Authentication:Schemes:Bearer</c>; in Development the
    /// keys of <c>dotnet user-jwts</c>) and, when its <c>Authority</c> is configured, those of the identity host, with which the
    /// other services call. Outside Development the service needs a trusted issuer and accepts no development signing key.
    /// </summary>
    public static IServiceCollection AddBookingAuthentication(
        this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        var bearer = configuration.GetSection("Authentication:Schemes:Bearer");
        if (!environment.IsDevelopment())
        {
            if (string.IsNullOrEmpty(bearer["Authority"]) || !bearer.GetSection("ValidAudiences").GetChildren().Any())
                throw new InvalidOperationException("Outside Development configure the trusted issuer: Authentication:Schemes:Bearer:Authority and ValidAudiences.");
            if (bearer.GetSection("SigningKeys").GetChildren().Any())
                throw new InvalidOperationException("A development signing key (dotnet user-jwts) is configured outside Development.");
        }

        services.AddAuthorization();
        var identityAuthority = configuration[$"Authentication:Schemes:{IdentityScheme}:Authority"]?.TrimEnd('/');
        if (string.IsNullOrEmpty(identityAuthority))
        {
            services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(KeepClaims);
            return services;
        }

        // Two issuers: the token's own (still unverified) issuer only selects the scheme, which then validates the token completely.
        services.AddAuthentication(ForwardingScheme)
            .AddPolicyScheme(ForwardingScheme, null, options => options.ForwardDefaultSelector = context =>
                IssuerOf(context.Request.Headers[HeaderNames.Authorization].ToString()) == identityAuthority
                    ? IdentityScheme
                    : JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(JwtBearerDefaults.AuthenticationScheme, KeepClaims)
            .AddJwtBearer(IdentityScheme, KeepClaims);
        return services;
    }

    /// <summary>The authentication of a host with embedded IAM: the identity host is its only issuer.</summary>
    public static IServiceCollection AddBookingIdentityAuthentication(this IServiceCollection services, IConfiguration configuration)
    {
        var identity = configuration.GetSection($"Authentication:Schemes:{IdentityScheme}");
        if (string.IsNullOrEmpty(identity["Authority"]) || !identity.GetSection("ValidAudiences").GetChildren().Any())
            throw new InvalidOperationException($"Configure the identity host: {identity.Path}:Authority and ValidAudiences.");

        services.AddAuthorization();
        services.AddAuthentication(IdentityScheme).AddJwtBearer(IdentityScheme, KeepClaims);
        return services;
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
            return new JsonWebTokenHandler().ReadJsonWebToken(authorization[prefix.Length..].Trim()).Issuer?.TrimEnd('/'); // null for "iss": null
        }
        catch (ArgumentException)
        {
            return null; // malformed: the default scheme rejects it
        }
    }
}
