using NEvo.Authorization;

namespace Shop.Refunds.Authorization;

public sealed class ApproveRefunds : IPermissionDefinition
{
    public static PermissionDescriptor Descriptor { get; } =
        Permission.Define("refunds.approve", "Approve refunds").ScopedBy(ShopScope.Shop);
}
