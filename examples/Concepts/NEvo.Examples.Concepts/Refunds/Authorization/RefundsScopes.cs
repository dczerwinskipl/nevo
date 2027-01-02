using NEvo.Authorization;

namespace Shop.Refunds.Authorization;

public static class ShopScope
{
    public static readonly ScopeDimension<Guid> Shop = new("shop");
}
