using NEvo.Messaging.Context;

namespace Shop.Invoicing.UseCases;

public sealed class InvoiceNotFoundException(Guid id) : ResourceNotFoundException($"Invoice {id} not found.");
