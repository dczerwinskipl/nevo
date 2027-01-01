namespace Shop.Invoicing.UseCases;

public sealed record InvoiceDto(Guid Id, string Number, decimal Amount);
