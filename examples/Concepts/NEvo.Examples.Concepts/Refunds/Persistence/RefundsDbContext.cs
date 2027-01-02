using Microsoft.EntityFrameworkCore;
using NEvo.Audit.EntityFramework;
using NEvo.EntityFramework;
using NEvo.Messaging.EntityFramework;
using Shop.Refunds.Domain;

namespace Shop.Refunds.Persistence;

public sealed class RefundsDbContext(DbContextOptions<RefundsDbContext> options)
    : DbContext(options), IOperationDbContext
{
    public DbSet<RefundOrder> Orders => Set<RefundOrder>();
    public DbSet<Domain.Shop> Shops => Set<Domain.Shop>();
    public DbSet<OperationRow> Operations => Set<OperationRow>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<RefundOrder>(order =>
        {
            order.HasKey(x => x.Id);
            order.Property(x => x.Id).ValueGeneratedNever();
            order.Property(x => x.ShopId);
            order.Property(x => x.PaidAmount);
            order.HasVersion();
        });

        modelBuilder.Entity<Domain.Shop>(shop => shop.HasKey(x => x.Id));

        modelBuilder.ApplyOperationConfiguration("operations");
        modelBuilder.ApplyNevoAudit("audit");
    }
}
