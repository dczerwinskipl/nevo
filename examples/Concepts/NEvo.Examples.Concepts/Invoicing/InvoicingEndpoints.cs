using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using NEvo.Authorization;
using Shop.Invoicing.Authorization;
using Shop.Invoicing.UseCases;

namespace Shop.Invoicing;

public static class InvoicingEndpoints
{
    public static IEndpointRouteBuilder MapInvoicing(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/reports/export", (ReportService reports, CancellationToken ct) => reports.ExportAsync(ct))
            .RequirePermission<ExportReports>();                               // HTTP edge check, complements message checks
        return endpoints;
    }
}
