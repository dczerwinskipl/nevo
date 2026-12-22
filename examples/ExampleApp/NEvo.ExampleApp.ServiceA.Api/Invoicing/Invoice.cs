using NEvo.Messaging.Context;

namespace NEvo.ExampleApp.ServiceA.Api.Invoicing;

public enum InvoiceStatus { Draft, Issued, Paid, Archived }

/// <summary>An invoice of one company. The company is the authorization scope.</summary>
public sealed class Invoice
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public string Number { get; private set; } = "";
    public Guid CompanyId { get; private set; }
    public decimal Amount { get; private set; }
    public InvoiceStatus Status { get; private set; }

    public static Invoice Create(Guid companyId, string number, decimal amount) =>
        new() { CompanyId = companyId, Number = number, Amount = amount };

    public void ChangeAmount(decimal amount) => Amount = amount;

    public void ChangeCompany(Guid companyId) => CompanyId = companyId;

    public void Approve() => Status = InvoiceStatus.Issued;

    /// <summary>Test and demo seeding only.</summary>
    public static Invoice Seed(Guid id, Guid companyId, string number, decimal amount, InvoiceStatus status)
    {
        var invoice = Create(companyId, number, amount);
        invoice.Id = id;
        invoice.Status = status;
        return invoice;
    }
}

public sealed record InvoiceDto(Guid Id, string Number, decimal Amount);

public sealed record InvoicePage(IReadOnlyList<InvoiceDto> Items, int Total);

/// <summary>Absent and not-visible invoices are the same 404: nothing reveals that a hidden row exists.</summary>
public sealed class InvoiceNotFoundException(Guid id) : ResourceNotFoundException($"Invoice {id} not found.");
