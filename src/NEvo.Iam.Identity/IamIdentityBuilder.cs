using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using NEvo.Core;

namespace NEvo.Iam.Identity;

/// <summary>Configures NEvo.Iam.Identity (<c>AddNevoIamIdentity</c>).</summary>
public sealed class IamIdentityBuilder
{
    internal IamIdentityBuilder(IServiceCollection services, IamIdentityRegistration registration)
    {
        Services = services;
        Registration = registration;
    }

    internal IServiceCollection Services { get; }

    internal IamIdentityRegistration Registration { get; }

    /// <summary>Declares an API scope; an access token granted it carries the resources as <c>aud</c>.</summary>
    public IamIdentityBuilder AddScope(string scope, params string[] resources)
    {
        Check.NullOrEmpty(scope);
        Check.Null(resources);
        Registration.Scopes[scope] = [.. resources];
        return this;
    }

    /// <summary>The certificate that signs tokens; overrides <c>Iam:Identity:SigningCertificate</c>.</summary>
    public IamIdentityBuilder UseSigningCertificate(X509Certificate2 certificate)
    {
        Registration.SigningCertificate = Check.Null(certificate);
        return this;
    }

    /// <summary>The certificate that encrypts authorization codes and refresh tokens; overrides <c>Iam:Identity:EncryptionCertificate</c>.</summary>
    public IamIdentityBuilder UseEncryptionCertificate(X509Certificate2 certificate)
    {
        Registration.EncryptionCertificate = Check.Null(certificate);
        return this;
    }

    /// <summary>
    /// A replaced signing certificate that is still published and validates tokens it signed, but signs nothing new. Added to
    /// <c>Iam:Identity:RetiringSigningCertificates</c>.
    /// </summary>
    public IamIdentityBuilder AddRetiringSigningCertificate(X509Certificate2 certificate)
    {
        Registration.RetiringSigningCertificates.Add(Check.Null(certificate));
        return this;
    }

    /// <summary>
    /// A replaced encryption certificate that still decrypts codes and refresh tokens issued with it, but encrypts nothing new.
    /// Added to <c>Iam:Identity:RetiringEncryptionCertificates</c>.
    /// </summary>
    public IamIdentityBuilder AddRetiringEncryptionCertificate(X509Certificate2 certificate)
    {
        Registration.RetiringEncryptionCertificates.Add(Check.Null(certificate));
        return this;
    }

    /// <summary>ASP.NET Core Identity options: password policy, lockout, sign-in requirements.</summary>
    public IamIdentityBuilder ConfigureIdentity(Action<IdentityOptions> configure)
    {
        Services.Configure(Check.Null(configure));
        return this;
    }
}

/// <summary>Registration-time state of <c>AddNevoIamIdentity</c>, read by the server configuration and the startup validation.</summary>
internal sealed class IamIdentityRegistration(IServiceCollection services)
{
    public IServiceCollection Services { get; } = services;

    public bool IsDevelopment { get; set; }

    public X509Certificate2? SigningCertificate { get; set; }

    public X509Certificate2? EncryptionCertificate { get; set; }

    public List<X509Certificate2> RetiringSigningCertificates { get; } = [];

    public List<X509Certificate2> RetiringEncryptionCertificates { get; } = [];

    public Dictionary<string, string[]> Scopes { get; } = new(StringComparer.Ordinal);

    /// <summary>The store descriptors NEvo registered (startup rows 1 and 2).</summary>
    public Dictionary<Type, ServiceDescriptor> Stores { get; } = [];

    /// <summary>Set by <c>MapNevoIamIdentity</c>; the protocol middleware is inert until then.</summary>
    public bool EndpointsMapped { get; set; }
}
