using Microsoft.EntityFrameworkCore;
using NEvo.Audit.EntityFramework;
using Shop.Invoicing.Domain;

namespace Shop.Invoicing.Persistence;

public sealed class ShopDbContext(DbContextOptions<ShopDbContext> options) : DbContext(options)
{
    public DbSet<Invoice> Invoices => Set<Invoice>();

    // The audit table of this store; a host that audits nothing leaves it empty.
    protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.ApplyNevoAudit("audit");
}
