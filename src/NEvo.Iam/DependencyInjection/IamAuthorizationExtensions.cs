using NEvo.Authorization;
using NEvo.Iam;

namespace Microsoft.Extensions.DependencyInjection;

public static class IamAuthorizationExtensions
{
    /// <summary>
    /// Selects embedded IAM as the access provider (<see cref="IamAccessProvider"/>) and registers the six IAM permissions
    /// (<c>iam.catalog.read</c>, <c>iam.roles.read</c>, <c>iam.roles.manage</c>, <c>iam.access.read</c>, <c>iam.access.manage</c>,
    /// <c>iam.audit.read</c>), all unscoped. Pair it with <c>AddNevoIam</c>.
    /// </summary>
    public static NevoAuthorizationBuilder UseNevoIam(this NevoAuthorizationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder
            .AddPermission<ReadCatalog>()
            .AddPermission<ReadRoles>()
            .AddPermission<ManageRoles>()
            .AddPermission<ReadAccess>()
            .AddPermission<ManageAccess>()
            .AddPermission<ReadAudit>()
            .UseAccessProvider<IamAccessProvider>();
    }
}
