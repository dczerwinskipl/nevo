using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using NEvo.Authorization;
using NEvo.Messaging.Handling;

namespace Shop.Refunds;

public static class ShopScope
{
    public static readonly ScopeDimension<Guid> Shop = new("shop");
}

public sealed class ApproveRefunds : IPermissionDefinition
{
    public static PermissionDescriptor Descriptor { get; } =
        Permission.Define("refunds.approve", "Approve refunds").ScopedBy(ShopScope.Shop);
}

public sealed class RefundBindings : IScopeBindingProvider
{
    public void Configure(ScopeBindingBuilder bindings)
    {
        bindings.For<ApproveRefund>().Dimension(ShopScope.Shop, cmd => cmd.ShopId);
        bindings.For<RefundOrder>().Dimension(ShopScope.Shop, order => order.ShopId);
    }
}

public static class RefundsModule
{
    public static IServiceCollection AddRefunds(this IServiceCollection services)
    {
        services.Configure<MessageHandlerExtractorConfiguration>(o =>
        {
            o.Handlers.Add(typeof(ApproveRefundHandler));
            o.Handlers.Add(typeof(RecordApprovedRefundAccountEntryHandler));
            o.Handlers.Add(typeof(RenameShopHandler));
        });

        return services;
    }

    public static IEndpointRouteBuilder MapRefunds(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapCommandEndpoint<ApproveRefund, ApprovedRefund>("/api/refunds/approve")
            .RequireAuthorization();
        endpoints.MapCommandEndpoint<RenameShop>("/api/shops/rename");
        return endpoints;
    }
}
