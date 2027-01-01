using NEvo.Authorization;

namespace Shop.Invoicing.Authorization;

public static class InvoiceScopes { public static readonly ScopeDimension<Guid> Company = new("company"); }
