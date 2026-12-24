using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.Tokens;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using NEvo.Core;
using NEvo.Iam;
using NEvo.Iam.Identity;
using NEvo.Iam.Identity.Accounts;
using NEvo.Iam.Identity.Clients;
using NEvo.Iam.Identity.Features;
using NEvo.Iam.Identity.Login;
using NEvo.Iam.Identity.Persistence;
using NEvo.Iam.Identity.Protocol;
using OpenIddict.Abstractions;
using OpenIddict.EntityFrameworkCore.Models;
using OpenIddict.Server;

namespace Microsoft.Extensions.DependencyInjection;

public static class IamIdentityServiceCollectionExtensions
{
    /// <summary>
    /// Registers ASP.NET Core Identity (<see cref="IamUser"/>, no roles) and the OpenIddict server with their stores on
    /// <see cref="IamDbContext"/>, so the host must not call <c>AddEntityFrameworkStores</c> or <c>UseEntityFrameworkCore</c>
    /// for them. Needs <c>AddNevoIam</c> with <c>UseDbContext</c>. Flows: authorization code with PKCE, client credentials and
    /// refresh token. Call it once, after <c>AddNevoIam</c>; map the endpoints with <c>MapNevoIamIdentity</c>. It also adds the
    /// account and client management commands and queries; register their permissions with authorization
    /// (<c>AddPermissionsFrom(typeof(IamUser).Assembly)</c>).
    /// </summary>
    public static IServiceCollection AddNevoIamIdentity(
        this IServiceCollection services, IConfiguration configuration, Action<IamIdentityBuilder>? configure = null)
    {
        Check.Null(services);
        Check.Null(configuration);
        if (services.Any(d => d.ServiceType == typeof(IamIdentityRegistration)))
            throw new InvalidOperationException("AddNevoIamIdentity must be called exactly once.");

        var section = configuration.GetSection(IamIdentityOptions.SectionName);
        var registration = new IamIdentityRegistration(services)
        {
            // Without a registered host environment the host is treated as production.
            IsDevelopment = (services.LastOrDefault(d => d.ServiceType == typeof(IHostEnvironment))?.ImplementationInstance
                as IHostEnvironment)?.IsDevelopment() == true,
            SigningCertificate = LoadCertificate(section.GetSection("SigningCertificate")),
            EncryptionCertificate = LoadCertificate(section.GetSection("EncryptionCertificate"))
        };
        registration.RetiringSigningCertificates.AddRange(LoadCertificates(section.GetSection("RetiringSigningCertificates")));
        registration.RetiringEncryptionCertificates.AddRange(LoadCertificates(section.GetSection("RetiringEncryptionCertificates")));
        services.AddSingleton(registration);

        // NEvo's password policy default, before the host's ConfigureIdentity, which overrides it.
        services.Configure<IdentityOptions>(identity => identity.Password.RequiredLength = 12);
        configure?.Invoke(new IamIdentityBuilder(services, registration));

        services.AddOptions<IamIdentityOptions>().Bind(section).ValidateOnStart();
        services.AddSingleton<IValidateOptions<IamIdentityOptions>, IamIdentityStartupValidator>();
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IIamModelContributor, IamIdentityModelContributor>());

        AddIdentity(services, registration);
        AddServer(services, registration, section.Get<IamIdentityOptions>() ?? new IamIdentityOptions());
        AddAccounts(services);
        IamIdentityManagement.Register(services);
        // The management endpoints require an authenticated request.
        services.AddAuthorization();

        services.AddScoped<IamClientRegistrations>();
        services.AddScoped<IamClientWrites>();
        services.AddSingleton<RedirectTrust>();
        services.AddSingleton<IHostedService>(sp => sp.GetRequiredService<RedirectTrust>());
        services.AddSingleton<IamTokenPruningService>();
        services.AddSingleton<IHostedService>(sp => sp.GetRequiredService<IamTokenPruningService>());

        services.AddSingleton<LoginScreens>();
        // The cookie of the login and sign-out forms; Identity's cookies are configured the same way.
        services.AddAntiforgery(antiforgery => antiforgery.Cookie.SecurePolicy = CookieSecurePolicy.Always);
        services.AddSingleton<IamProtocolMiddleware>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IStartupFilter, IamProtocolStartupFilter>());
        return services;
    }

    /// <summary>
    /// Maps the authorization, token and logout endpoints (introspection and revocation are served by OpenIddict itself) and
    /// activates the protocol scope around all five. The host adds <c>UseAuthentication</c> and then <c>UseAuthorization</c>. Also maps the account and client
    /// management API under <paramref name="prefix"/>; its endpoints require authentication by the host's default authorization
    /// policy.
    /// </summary>
    public static IEndpointRouteBuilder MapNevoIamIdentity(this IEndpointRouteBuilder endpoints, string prefix = "/iam")
    {
        Check.Null(endpoints);
        Check.Null(prefix);
        endpoints.ServiceProvider.GetRequiredService<IamIdentityRegistration>().EndpointsMapped = true;

        endpoints.MapMethods(IamIdentityEndpoints.Authorization, [HttpMethods.Get, HttpMethods.Post], (Delegate)IamTokenEndpoints.AuthorizeAsync)
            .ExcludeFromDescription();
        endpoints.MapMethods(IamIdentityEndpoints.Token, [HttpMethods.Post], (Delegate)IamTokenEndpoints.TokenAsync).ExcludeFromDescription();
        endpoints.MapMethods(IamIdentityEndpoints.Logout, [HttpMethods.Get, HttpMethods.Post], (Delegate)IamTokenEndpoints.LogoutAsync)
            .ExcludeFromDescription();
        LoginScreens.MapFiles(endpoints);
        IamIdentityManagementEndpoints.Map(endpoints, prefix);
        return endpoints;
    }

    /// <summary>
    /// Maps the login pages (<see cref="IamLoginPaths"/>): password, second factor, password reset and MFA enrollment. Their look
    /// comes from <see cref="IamLoginOptions"/>. A host with pages of its own leaves this call out and uses
    /// <see cref="IIamSignInService"/> and <see cref="IIamAccountSelfService"/>.
    /// </summary>
    public static IEndpointRouteBuilder MapNevoIamLogin(this IEndpointRouteBuilder endpoints)
    {
        LoginEndpoints.Map(Check.Null(endpoints));
        return endpoints;
    }

    private static void AddIdentity(IServiceCollection services, IamIdentityRegistration registration)
    {
        var store = ServiceDescriptor.Scoped<IUserStore<IamUser>, UserOnlyStore<IamUser, IamDbContext, string>>();
        services.Add(store);
        registration.Stores[store.ServiceType] = store;

        services.AddIdentityCore<IamUser>().AddSignInManager().AddDefaultTokenProviders();
        services.AddAuthentication().AddIdentityCookies();

        // The periodic validation also ends a password-only session of an account that needs MFA (§7f).
        services.RemoveAll<ISecurityStampValidator>();
        services.AddScoped<ISecurityStampValidator, IamSecurityStampValidator>();

        services.ConfigureApplicationCookie(cookie => Secure(cookie.Cookie, SameSiteMode.Lax));
        services.AddOptions<Microsoft.AspNetCore.Authentication.Cookies.CookieAuthenticationOptions>(IdentityConstants.TwoFactorUserIdScheme)
            .Configure<IOptions<IamIdentityOptions>>((cookie, options) =>
            {
                Secure(cookie.Cookie, SameSiteMode.Strict);
                cookie.ExpireTimeSpan = options.Value.TwoFactorChallengeLifetime;
                cookie.SlidingExpiration = false;
            });

        static void Secure(CookieBuilder cookie, SameSiteMode sameSite)
        {
            cookie.HttpOnly = true;
            cookie.SecurePolicy = CookieSecurePolicy.Always;
            cookie.SameSite = sameSite;
        }
    }

    private static void AddAccounts(IServiceCollection services)
    {
        services.AddHttpContextAccessor();
        services.AddScoped<IamMfaRequirement>();
        services.AddScoped<IamEnrollmentCodes>();
        services.AddScoped<IamAccountOperations>();
        services.AddScoped<IIamSignInService, IamSignInService>();
        services.AddScoped<IIamAccountSelfService, IamAccountSelfService>();
        services.AddScoped<IIamMfaEnrollmentAuthorization, IamMfaEnrollmentAuthorization>();
        services.AddSingleton<IamAccountRateLimiter>();
        services.AddSingleton<IamDummyPassword>();

        services.Configure<IdentityOptions>(identity => identity.Tokens.PasswordResetTokenProvider = IamPasswordResetTokenProvider.ProviderName);
        new IdentityBuilder(typeof(IamUser), services)
            .AddTokenProvider<IamPasswordResetTokenProvider>(IamPasswordResetTokenProvider.ProviderName);
        services.AddOptions<IamPasswordResetTokenOptions>().Configure<IOptions<IamIdentityOptions>>(
            (token, options) => token.TokenLifespan = options.Value.PasswordResetTokenLifetime);

        // The enrollment cookie has its own scheme: it is no session and authorizes nothing but the enrollment calls.
        services.AddAuthentication().AddCookie(IamMfaEnrollmentScheme.Name);
        services.AddOptions<Microsoft.AspNetCore.Authentication.Cookies.CookieAuthenticationOptions>(IamMfaEnrollmentScheme.Name)
            .Configure<IOptions<IamIdentityOptions>>((cookie, options) =>
            {
                cookie.Cookie.Name = IamMfaEnrollmentScheme.Name;
                cookie.Cookie.HttpOnly = true;
                cookie.Cookie.SecurePolicy = CookieSecurePolicy.Always;
                cookie.Cookie.SameSite = SameSiteMode.Strict;
                cookie.ExpireTimeSpan = options.Value.MfaEnrollmentLifetime;
                cookie.SlidingExpiration = false;
            });

        // A revalidated session is rebuilt from the account; it keeps how it was authenticated.
        services.PostConfigure<SecurityStampValidatorOptions>(stamp =>
        {
            var next = stamp.OnRefreshingPrincipal;
            stamp.OnRefreshingPrincipal = async context =>
            {
                if (context.CurrentPrincipal is { } current && IamMfaRule.Proved(current)
                    && context.NewPrincipal?.Identity is System.Security.Claims.ClaimsIdentity identity
                    && !IamMfaRule.Proved(context.NewPrincipal))
                {
                    identity.AddClaim(new(IamMfaRule.Claim, IamMfaRule.Mfa));
                }

                if (next is not null)
                    await next(context);
            };
        });
    }

    private static void AddServer(IServiceCollection services, IamIdentityRegistration registration, IamIdentityOptions options)
    {
        services.AddOpenIddict()
            .AddCore(core =>
            {
                core.UseEntityFrameworkCore().UseDbContext<IamDbContext>().DisableBulkOperations();
                core.ReplaceApplicationStore<OpenIddictEntityFrameworkCoreApplication, IamOpenIddictApplicationStore>();
                core.ReplaceAuthorizationStore<OpenIddictEntityFrameworkCoreAuthorization, IamOpenIddictAuthorizationStore>();
                core.ReplaceTokenStore<OpenIddictEntityFrameworkCoreToken, IamOpenIddictTokenStore>();
            })
            .AddServer(server =>
            {
                server.SetAuthorizationEndpointUris(IamIdentityEndpoints.Authorization)
                    .SetTokenEndpointUris(IamIdentityEndpoints.Token)
                    .SetEndSessionEndpointUris(IamIdentityEndpoints.Logout)
                    .SetIntrospectionEndpointUris(IamIdentityEndpoints.Introspection)
                    .SetRevocationEndpointUris(IamIdentityEndpoints.Revocation);

                server.AllowAuthorizationCodeFlow()
                    .AllowClientCredentialsFlow()
                    .AllowRefreshTokenFlow()
                    .RequireProofKeyForCodeExchange();
                // OpenIddict also enables "plain", which sends the verifier itself in the authorization request.
                server.Configure(o => o.CodeChallengeMethods.Remove(OpenIddictConstants.CodeChallengeMethods.Plain));

                server.RegisterScopes([OpenIddictConstants.Scopes.OfflineAccess, .. registration.Scopes.Keys]);
                server.SetAccessTokenLifetime(options.AccessTokenLifetime);
                server.SetRefreshTokenLifetime(options.RefreshTokenLifetime);
                if (options.Issuer is not null)
                    server.SetIssuer(options.Issuer);

                // Access tokens are signed, not encrypted, so resource servers validate them with the published keys.
                server.DisableAccessTokenEncryption();
                if (registration.SigningCertificate is not null)
                    server.AddSigningCertificate(registration.SigningCertificate);
                else if (registration.IsDevelopment)
                    server.AddDevelopmentSigningCertificate();
                if (registration.EncryptionCertificate is not null)
                    server.AddEncryptionCertificate(registration.EncryptionCertificate);
                else if (registration.IsDevelopment)
                    server.AddDevelopmentEncryptionCertificate();
                foreach (var certificate in registration.RetiringSigningCertificates)
                    server.AddSigningCertificate(certificate);
                foreach (var certificate in registration.RetiringEncryptionCertificates)
                    server.AddEncryptionCertificate(certificate);

                server.AddEventHandler<OpenIddictServerEvents.ProcessRequestContext>(handler => handler
                    .UseSingletonHandler<IamTokenRateLimiter>()
                    .SetOrder(OpenIddictServerHandlers.InferEndpointType.Descriptor.Order + 500));
                server.AddEventHandler(RedirectTrustAuthorizationHandler.Descriptor);
                server.AddEventHandler(RedirectTrustEndSessionHandler.Descriptor);

                server.UseAspNetCore()
                    .EnableAuthorizationEndpointPassthrough()
                    .EnableTokenEndpointPassthrough()
                    .EnableEndSessionEndpointPassthrough();
            });

        // OpenIddict issues with the first credential and orders certificates by expiry, so retiring ones are moved behind.
        // Registered after AddServer: it runs after OpenIddict's own ordering.
        services.PostConfigure<OpenIddictServerOptions>(server =>
        {
            MoveBehind(server.SigningCredentials, c => c.Key, registration.RetiringSigningCertificates, registration.SigningCertificate);
            MoveBehind(server.EncryptionCredentials, c => c.Key, registration.RetiringEncryptionCertificates, registration.EncryptionCertificate);
        });

        foreach (var service in new[]
                 {
                     typeof(IOpenIddictApplicationStore<OpenIddictEntityFrameworkCoreApplication>),
                     typeof(IOpenIddictAuthorizationStore<OpenIddictEntityFrameworkCoreAuthorization>),
                     typeof(IOpenIddictTokenStore<OpenIddictEntityFrameworkCoreToken>)
                 })
        {
            registration.Stores[service] = services.Last(d => !d.IsKeyedService && d.ServiceType == service);
        }
    }

    private static void MoveBehind<TCredentials>(
        List<TCredentials> credentials, Func<TCredentials, SecurityKey> key,
        List<X509Certificate2> retiring, X509Certificate2? active)
    {
        bool IsRetiring(TCredentials item)
            => key(item) is X509SecurityKey { Certificate.Thumbprint: var thumbprint }
               && thumbprint != active?.Thumbprint
               && retiring.Exists(c => c.Thumbprint == thumbprint);

        var ordered = credentials.OrderBy(IsRetiring).ToList(); // stable: the order within each group stays
        credentials.Clear();
        credentials.AddRange(ordered);
    }

    private static IEnumerable<X509Certificate2> LoadCertificates(IConfigurationSection section)
        => section.GetChildren().Select(child => LoadCertificate(child)
            ?? throw new InvalidOperationException($"'{child.Path}' names no certificate: set its Path.")).ToList();

    private static X509Certificate2? LoadCertificate(IConfigurationSection section)
        => section["Path"] is { Length: > 0 } path
            ? X509CertificateLoader.LoadPkcs12FromFile(path, section["Password"])
            : null;
}
