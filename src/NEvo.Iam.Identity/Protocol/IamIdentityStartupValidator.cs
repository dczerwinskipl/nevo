using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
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

        // Before the server options are read: without keys OpenIddict fails there with a less helpful message.
        if (!registration.IsDevelopment && (registration.SigningCertificate is null || registration.EncryptionCertificate is null))
            return ValidateOptionsResult.Fail(
                "NEvo.Iam.Identity needs a signing and an encryption certificate outside Development: configure "
                + "Iam:Identity:SigningCertificate and Iam:Identity:EncryptionCertificate, or call UseSigningCertificate and "
                + "UseEncryptionCertificate.");

        var errors = new List<string>();
        ValidateServer(services.GetRequiredService<IOptionsMonitor<OpenIddictServerOptions>>().CurrentValue, errors);
        return errors.Count > 0 ? ValidateOptionsResult.Fail(errors) : ValidateOptionsResult.Success;
    }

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
        var configured = new[] { registration.SigningCertificate!.Thumbprint, registration.EncryptionCertificate!.Thumbprint };
        var keys = server.SigningCredentials.Select(c => c.Key).Concat(server.EncryptionCredentials.Select(c => c.Key));
        if (keys.Any(key => key is not X509SecurityKey certificate || !configured.Contains(certificate.Certificate.Thumbprint)))
            errors.Add("Only the configured certificates may be used as keys outside Development.");
    }
}
