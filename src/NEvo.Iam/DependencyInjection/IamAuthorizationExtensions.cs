using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NEvo.Authorization;
using NEvo.Authorization.Extensibility;
using NEvo.Iam;
using NEvo.Iam.Management;

namespace Microsoft.Extensions.DependencyInjection;

public static class IamAuthorizationExtensions
{
    /// <summary>
    /// Selects embedded IAM as the access provider (<see cref="IamAccessProvider"/>) and registers the six IAM permissions
    /// (<c>iam.catalog.read</c>, <c>iam.roles.read</c>, <c>iam.roles.manage</c>, <c>iam.access.read</c>, <c>iam.access.manage</c>,
    /// <c>iam.audit.read</c>), all unscoped. Pair it with <c>AddNevoIam</c>. It is the only registration of the provider: startup
    /// fails when an IAM management permission is registered and another <see cref="IAccessProvider"/> is active.
    /// </summary>
    public static NevoAuthorizationBuilder UseNevoIam(this NevoAuthorizationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        // The provider's constructor is internal, so it is registered with a factory; the startup check knows it by descriptor.
        var provider = ServiceDescriptor.Scoped<IAccessProvider>(sp => new IamAccessProvider(
            sp.GetRequiredService<IDbContextFactory<IamDbContext>>(),
            sp.GetRequiredService<IamDefinitions>(),
            sp.GetRequiredService<IamMfaRule>(),
            sp.GetService<ILogger<IamAccessProvider>>()));
        builder.Services.Add(provider);
        builder.Services.AddSingleton(new IamAccessProviderRegistration(provider));
        builder.Services.TryAddSingleton(sp => new IamMfaRule(sp.GetService<IHostEnvironment>()));

        return builder
            .AddPermission<ReadCatalog>()
            .AddPermission<ReadRoles>()
            .AddPermission<ManageRoles>()
            .AddPermission<ReadAccess>()
            .AddPermission<ManageAccess>()
            .AddPermission<ReadAudit>();
    }
}
