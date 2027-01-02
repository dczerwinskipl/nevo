using LanguageExt;
using NEvo.Ddd;
using static LanguageExt.Prelude;

namespace Shop.Invoicing.Domain;

public enum InvoiceStatus { Draft, Issued, Paid, Archived }

public static class InvoiceRefusals
{
    public static readonly Refusal NotADraft = new("invoice.not-draft", "Only a draft can be issued.");
    public static readonly Refusal NotIssued = new("invoice.not-issued", "Only an issued invoice can be paid.");
    public static readonly Refusal OtherAmount = new("invoice.other-amount", "The payment differs from the amount of the invoice.");
}

public sealed class Invoice
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public string Number { get; private set; } = "";
    public Guid CompanyId { get; private set; }
    public decimal Amount { get; private set; }
    public InvoiceStatus Status { get; private set; }
    public List<InvoiceLine> Lines { get; } = [];

    public static Invoice Create(Guid companyId, string number, decimal amount) =>
        new() { CompanyId = companyId, Number = number, Amount = amount };

    public void ChangeAmount(decimal amount) => Amount = amount;

    public void ChangeCompany(Guid companyId) => CompanyId = companyId;

    public Either<Refusal, Unit> Issue()
    {
        if (Status != InvoiceStatus.Draft)
        {
            return InvoiceRefusals.NotADraft;
        }

        Status = InvoiceStatus.Issued;
        return unit;
    }

    public Either<Refusal, Unit> RecordPayment(decimal amount)
    {
        if (Status != InvoiceStatus.Issued)
        {
            return InvoiceRefusals.NotIssued;
        }

        if (amount != Amount)
        {
            return InvoiceRefusals.OtherAmount;
        }

        Status = InvoiceStatus.Paid;
        return unit;
    }
}

public sealed class InvoiceLine { public Guid Id { get; set; } public string Product { get; set; } = ""; public decimal Amount { get; set; } }
