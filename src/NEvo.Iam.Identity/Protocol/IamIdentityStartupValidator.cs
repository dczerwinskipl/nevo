using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using NEvo.Iam.Identity.Login;
using OpenIddict.Abstractions;
using OpenIddict.EntityFrameworkCore;
using OpenIddict.Server;

namespace NEvo.Iam.Identity.Protocol;

/// <summary>
/// Startup validation of NEvo.Iam.Identity: the rejected persistence configurations 1 and 2 (architecture §7b), the key material
/// required outside Development and the enabled flows.
/// </summary>
internal sealed class IamIdentityStartupValidator(IamIdentityRegistration registration, IServiceProvider services)
    : IValidateOptions<IamIdentityOptions>
{
    public ValidateOptionsResult Validate(string? name, IamIdentityOptions options)
    {
        var descriptors = registration.Services.Where(d => !d.IsKeyedService).ToArray();

        var persistence = new List<string>();
        ValidateIdentityStores(descriptors, persistence);
        ValidateOpenIddictStores(descriptors, persistence);
        if (persistence.Count > 0)
            throw new IamPersistenceConfigurationException(
                "The IAM persistence configuration is rejected:" + Environment.NewLine + string.Join(Environment.NewLine, persistence));

        var settings = new List<string>();
        if (options.TokenRequestLimit <= 0)
            settings.Add("Iam:Identity:TokenRequestLimit must be positive.");
        if (options.TokenRequestWindow <= TimeSpan.Zero)
            settings.Add("Iam:Identity:TokenRequestWindow must be positive.");
        // The longest period a PeriodicTimer accepts.
        if (options.PruningInterval < TimeSpan.FromMilliseconds(1) || options.PruningInterval.TotalMilliseconds > uint.MaxValue - 1)
            settings.Add("Iam:Identity:PruningInterval must be between 1 millisecond and 49 days.");
        ValidateAccountProtections(options, settings);
        ValidateTrustedRedirectUris(options, settings);
        settings.AddRange(LoginScreens.Validate(options.Login, services.GetRequiredService<IHostEnvironment>()));
        if (settings.Count > 0)
            return ValidateOptionsResult.Fail(settings);

        // Before the server options are read: without keys OpenIddict fails there with a less helpful message.
        if (!registration.IsDevelopment && (registration.SigningCertificate is null || registration.EncryptionCertificate is null))
            return ValidateOptionsResult.Fail(
                "NEvo.Iam.Identity needs a signing and an encryption certificate outside Development: configure "
                + "Iam:Identity:SigningCertificate and Iam:Identity:EncryptionCertificate, or call UseSigningCertificate and "
                + "UseEncryptionCertificate.");

        // OpenIddict accepts the key set when any certificate is valid, which a retiring one would satisfy.
        if (!IsCurrent(registration.SigningCertificate) || !IsCurrent(registration.EncryptionCertificate))
            return ValidateOptionsResult.Fail("The configured signing and encryption certificates must be currently valid.");

        var errors = new List<string>();
        ValidateServer(services.GetRequiredService<IOptionsMonitor<OpenIddictServerOptions>>().CurrentValue, errors);
        return errors.Count > 0 ? ValidateOptionsResult.Fail(errors) : ValidateOptionsResult.Success;
    }

    // Architecture §7a: the password policy, the lockout and the account limits cannot be configured away.
    private void ValidateAccountProtections(IamIdentityOptions options, List<string> errors)
    {
        var identity = services.GetRequiredService<IOptions<IdentityOptions>>().Value;
        if (identity.Password.RequiredLength < 8)
            errors.Add("Identity's Password.RequiredLength must be at least 8.");
        if (!identity.Lockout.AllowedForNewUsers)
            errors.Add("Identity's Lockout.AllowedForNewUsers must stay enabled.");
        if (identity.Lockout.MaxFailedAccessAttempts is < 1 or > 20)
            errors.Add("Identity's Lockout.MaxFailedAccessAttempts must be between 1 and 20.");
        if (identity.Lockout.DefaultLockoutTimeSpan < TimeSpan.FromMinutes(1))
            errors.Add("Identity's Lockout.DefaultLockoutTimeSpan must be at least 1 minute.");
        if (options.AccountRequestLimit <= 0 || options.AccountRequestWindow <= TimeSpan.Zero)
            errors.Add("Iam:Identity:AccountRequestLimit and AccountRequestWindow must be positive.");
        if (options.TwoFactorChallengeLifetime <= TimeSpan.Zero || options.MfaEnrollmentLifetime <= TimeSpan.Zero
            || options.MfaEnrollmentCodeLifetime <= TimeSpan.Zero || options.PasswordResetTokenLifetime <= TimeSpan.Zero)
        {
            errors.Add("The Iam:Identity challenge, enrollment and password reset lifetimes must be positive.");
        }

        if (options.BootstrapMfaEnrollmentCode is { Length: > 0 and < 32 })
            errors.Add("Iam:Identity:BootstrapMfaEnrollmentCode must have at least 32 characters.");
    }

    // Architecture §7f: every entry is a complete, safe destination.
    private void ValidateTrustedRedirectUris(IamIdentityOptions options, List<string> errors)
    {
        foreach (var entry in options.TrustedRedirectUris)
        {
            if (RedirectTrust.EntryError(entry, registration.IsDevelopment) is { } error)
                errors.Add($"Iam:Identity:TrustedRedirectUris: '{entry}' is invalid: {error}.");
        }
    }

    private static bool IsCurrent(X509Certificate2? certificate)
        => certificate is null || (certificate.NotBefore <= DateTime.Now && DateTime.Now <= certificate.NotAfter);

    // Row 1: IamUser is stored by NEvo's IamDbContext-bound store and by nothing else.
    private void ValidateIdentityStores(ServiceDescriptor[] descriptors, List<string> errors)
        => RequireOnlyNevo(descriptors, typeof(IUserStore<IamUser>), "[1] The Identity user store", errors);

    // Row 2: the OpenIddict stores are NEvo's, on IamDbContext, and there is no Quartz pruning.
    private void ValidateOpenIddictStores(ServiceDescriptor[] descriptors, List<string> errors)
    {
        var contexts = descriptors.Where(d => d.ServiceType == typeof(IOpenIddictEntityFrameworkCoreContext)).ToArray();
        if (contexts.Length != 1
            || contexts[0].ImplementationType != typeof(OpenIddictEntityFrameworkCoreContext<IamDbContext>))
        {
            errors.Add("[2] The OpenIddict Entity Framework Core stores must use IamDbContext: the host must not call UseDbContext<TContext>().");
        }

        foreach (var (service, _) in registration.Stores.Where(s => s.Key != typeof(IUserStore<IamUser>)))
            RequireOnlyNevo(descriptors, service, $"[2] The OpenIddict store {service.GetGenericTypeDefinition().Name}", errors);

        // The scope store is OpenIddict's own Entity Framework Core store.
        var scopeStores = descriptors.Where(d => d.ServiceType.IsGenericType
                                                 && d.ServiceType.GetGenericTypeDefinition() == typeof(IOpenIddictScopeStore<>)).ToArray();
        if (scopeStores.Any(d => d.ImplementationType?.Assembly != typeof(IOpenIddictEntityFrameworkCoreContext).Assembly))
            errors.Add("[2] The OpenIddict scope store was replaced; only the Entity Framework Core store on IamDbContext is supported.");

        // Recognised by namespace: NEvo references no Quartz package.
        if (registration.Services.Any(d => !d.IsKeyedService
                                           && d.ImplementationType?.Namespace?.StartsWith("OpenIddict.Quartz", StringComparison.Ordinal) == true))
        {
            errors.Add("[2] OpenIddict's Quartz integration is not supported: NEvo's pruning service runs inside the protocol scope.");
        }
    }

    private void RequireOnlyNevo(ServiceDescriptor[] descriptors, Type service, string subject, List<string> errors)
    {
        var registered = descriptors.Where(d => d.ServiceType == service).ToArray();
        if (registered.Length != 1 || !ReferenceEquals(registered[0], registration.Stores[service]))
            errors.Add($"{subject} was replaced or registered again; only NEvo's registration on IamDbContext is supported "
                       + "(the host must not call AddEntityFrameworkStores or register its own store).");
    }

    private void ValidateServer(OpenIddictServerOptions server, List<string> errors)
    {
        string[] supported =
        [
            OpenIddictConstants.GrantTypes.AuthorizationCode,
            OpenIddictConstants.GrantTypes.ClientCredentials,
            OpenIddictConstants.GrantTypes.RefreshToken
        ];
        var others = server.GrantTypes.Except(supported, StringComparer.Ordinal).ToArray();
        if (others.Length > 0)
            errors.Add($"Grant types '{string.Join("', '", others)}' are not supported by NEvo.Iam.Identity.");
        if (!server.RequireProofKeyForCodeExchange)
            errors.Add("Proof Key for Code Exchange must stay required.");
        if (server.CodeChallengeMethods.Contains(OpenIddictConstants.CodeChallengeMethods.Plain))
            errors.Add("The 'plain' code challenge method is not supported; only S256.");

        if (registration.IsDevelopment)
            return;

        // Every key in use must come from a configured certificate: no ephemeral or development keys.
        if (!FromConfigured(server.SigningCredentials.Select(c => c.Key), registration.SigningCertificate!, registration.RetiringSigningCertificates)
            || !FromConfigured(server.EncryptionCredentials.Select(c => c.Key), registration.EncryptionCertificate!, registration.RetiringEncryptionCertificates))
        {
            errors.Add("Only the configured certificates may be used as keys outside Development.");
        }
    }

    private static bool FromConfigured(IEnumerable<SecurityKey> keys, X509Certificate2 active, List<X509Certificate2> retiring)
    {
        var configured = retiring.Append(active).Select(c => c.Thumbprint).ToHashSet(StringComparer.Ordinal);
        return keys.All(key => key is X509SecurityKey certificate && configured.Contains(certificate.Certificate.Thumbprint));
    }
}
