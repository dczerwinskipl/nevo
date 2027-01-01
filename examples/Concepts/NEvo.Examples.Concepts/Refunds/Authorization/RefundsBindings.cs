using NEvo.Authorization;
using Shop.Refunds.Domain;
using Shop.Refunds.UseCases;

namespace Shop.Refunds.Authorization;

public sealed class RefundBindings : IScopeBindingProvider
{
    public void Configure(ScopeBindingBuilder bindings)
    {
        bindings.For<ApproveRefund>().Dimension(ShopScope.Shop, command => command.ShopId);
        bindings.For<RefundOrder>().Dimension(ShopScope.Shop, order => order.ShopId);
    }
}
