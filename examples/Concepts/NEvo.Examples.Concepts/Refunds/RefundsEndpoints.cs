using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Shop.Refunds.UseCases;

namespace Shop.Refunds;

public static class RefundsEndpoints
{
    public static IEndpointRouteBuilder MapRefunds(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapCommandEndpoint<ApproveRefund, ApprovedRefund>("/api/refunds/approve")
            .RequireAuthorization();
        endpoints.MapCommandEndpoint<RenameShop>("/api/shops/rename")
            .RequireAuthorization();
        return endpoints;
    }
}
