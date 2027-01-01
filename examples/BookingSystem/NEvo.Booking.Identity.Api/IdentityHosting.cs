using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using NEvo.Audit.Internal;
using NEvo.Iam.Identity;
using OpenIddict.Validation.AspNetCore;

namespace NEvo.Booking.Identity.Api;

/// <summary>
/// The composition of the identity host. Only the database provider is a parameter, so the tests of the example run this same
/// composition on SQLite.
/// </summary>
public static class IdentityHosting
{
    /// <summary>Origins of browser clients that call the token endpoint themselves (<c>Example:AllowedOrigins</c>).</summary>
    private const string AllowedOriginsKey = "Example:AllowedOrigins";

    /// <summary>The admin console. A user who came from no application goes there after signing in or out.</summary>
    private const string ConsoleKey = "Example:Console";

    /// <summary>Where the management API of IAM is; the protocol endpoints and the login pages do not move.</summary>
    private const string ManagementApi = "/api/iam";

    public static WebApplicationBuilder AddExampleIdentity(this WebApplicationBuilder builder, Action<DbContextOptionsBuilder> database)
    {
        // nEvo: messaging with transactions, which the IAM operations run on
        builder.Services.AddMessages();
        builder.Services.AddCommands();
        builder.Services.AddQueries();
        builder.Services.AddTransactionalMessaging();
        builder.Services.AddEntityFrameworkMessageTransactions();

        // IAM and the identity provider share one database (IamDbContext)
        builder.Services.AddNevoIam(builder.Configuration, iam => iam.UseDbContext(database));
        builder.Services.AddNevoAuthorization(authorization => authorization
            .UseNevoIam()
            .AddPermissionsFrom(typeof(IamUser).Assembly) // the account and client management permissions of NEvo.Iam.Identity
            .AddMessageAuthorization()
            .AddHttpIdentity());

        // Development uses development certificates; elsewhere configure Iam:Identity:SigningCertificate and EncryptionCertificate.
        // Iam:Identity:TrustedRedirectUris lists every client's redirect and post-logout URI, here also in Development.
        builder.Services.AddNevoIamIdentity(builder.Configuration);

        // The management API (/api/iam) takes access tokens of this server, not the login cookie.
        builder.Services.AddOpenIddict().AddValidation(validation =>
        {
            validation.UseLocalServer();
            validation.UseAspNetCore();
        });
        builder.Services.AddAuthorization(options => options.DefaultPolicy =
            new AuthorizationPolicyBuilder(OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme).RequireAuthenticatedUser().Build());

        // Password links: by SMTP with Example:Smtp:Host, else in the log, and that only in Development.
        builder.Services.AddPasswordMail(builder.Configuration, builder.Environment);

        var origins = builder.Configuration.GetSection(AllowedOriginsKey).Get<string[]>() ?? [];
        builder.Services.AddCors(cors => cors.AddDefaultPolicy(policy => policy.WithOrigins(origins).AllowAnyHeader().WithMethods("GET", "POST")));

        builder.Services.AddHealthChecks().AddCheck<NevoAuditHealthCheck>(NevoAuditHealthCheck.Name);

        // After AddNevoIam: hosted services start in this order, so the bootstrap administrator already has the role.
        builder.Services.AddOptions<IdentitySetupOptions>().BindConfiguration(IdentitySetupOptions.SectionName);
        builder.Services.AddScoped<FirstAdministrator>();
        builder.Services.AddScoped<FirstPartyClient>();
        builder.Services.AddHostedService<IdentitySetup>();
        return builder;
    }

    public static WebApplication UseExampleIdentity(this WebApplication app)
    {
        app.UseHttpsRedirection();
        app.UseCors();
        app.UseAuthentication();
        app.UseAuthorization(); // after UseAuthentication, for the management API

        app.MapNevoIam(ManagementApi); // roles, permissions and the audit log, for the admin console
        app.MapNevoIamIdentity(ManagementApi);
        app.MapNevoIamLogin();
        if (app.Configuration[ConsoleKey] is { Length: > 0 } console)
            app.MapGet("/", () => Results.Redirect(console)).ExcludeFromDescription();
        return app;
    }
}
