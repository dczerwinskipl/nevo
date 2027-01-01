using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NEvo.Messaging.Handling;
using Shop.Invoicing.UseCases;

namespace Shop.Invoicing;

public static class InvoicingModule
{
    /// <summary>
    /// Registers the handlers of Invoicing and its statistics. The host registers <c>ShopDbContext</c>, transactions,
    /// messaging, authorization and, for the export of reports, an <c>IReportGenerator</c>.
    /// </summary>
    public static IServiceCollection AddInvoicing(this IServiceCollection services)
    {
        services.TryAddScoped<InvoiceStatistics>();

        return services.Configure<MessageHandlerExtractorConfiguration>(o =>
        {
            foreach (var handler in (Type[])
            [
                typeof(CreateInvoiceHandler), typeof(ChangeInvoiceAmountHandler), typeof(MoveInvoiceHandler),
                typeof(DeleteInvoiceHandler), typeof(PurgeDraftsHandler), typeof(ArchivePaidHandler),
                typeof(GetInvoicesHandler), typeof(GetInvoiceHandler), typeof(ExportReportHandler)
            ])
            {
                o.Handlers.Add(handler);
            }
        });
    }
}
