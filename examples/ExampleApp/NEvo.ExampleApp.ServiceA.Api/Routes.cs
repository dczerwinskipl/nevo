using NEvo.ExampleApp.ServiceA.Api.Invoicing;
using NEvo.ExampleApp.ServiceB.Api.ExampleDomain;

namespace Microsoft.AspNetCore.Routing;

public static class Routes
{
    /// <summary>
    /// Maps the invoice endpoints. <c>RequireAuthorization()</c> only demands an authenticated caller (401 otherwise); what the caller
    /// may do is decided by the message and handler checks (403 / 404).
    /// </summary>
    public static WebApplication MapServiceARoutes(this WebApplication app)
    {
        app.MapMessagesEndpoints().RequireAuthorization();
        app.MapQueryEndpoint<GetInvoices, InvoicePage>("/api/invoices").RequireAuthorization();
        app.MapQueryEndpoint<GetInvoice, InvoiceDto>("/api/invoices/{invoiceId:guid}").RequireAuthorization();
        app.MapCommandEndpoint<CreateInvoice>("/api/invoices").RequireAuthorization();
        app.MapCommandEndpoint<ChangeInvoiceAmount>("/api/invoices/change-amount").RequireAuthorization();
        app.MapCommandEndpoint<MoveInvoice>("/api/invoices/move").RequireAuthorization();
        app.MapCommandEndpoint<ApproveInvoice>("/api/invoices/approve").RequireAuthorization();
        app.MapCommandEndpoint<DeleteInvoice>("/api/invoices/delete").RequireAuthorization();
        app.MapCommandEndpoint<ServiceBCommand>("/api/world").RequireAuthorization();
        return app;
    }
}
