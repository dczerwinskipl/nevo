using Microsoft.EntityFrameworkCore;
using NEvo.Audit.EntityFramework;
using NEvo.EntityFramework;
using NEvo.Messaging.EntityFramework;
using Shop.Accounts;

namespace Shop.Refunds;

public sealed class RefundsDbContext(DbContextOptions<RefundsDbContext> options)
    : DbContext(options), IOperationDbContext
{
    public DbSet<RefundOrder> Orders => Set<RefundOrder>();
    public DbSet<Shop> Shops => Set<Shop>();
    public DbSet<AccountEntry> AccountEntries => Set<AccountEntry>();
    public DbSet<OperationRow> Operations => Set<OperationRow>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<RefundOrder>(order =>
        {
            order.HasKey(x => x.Id);
            order.HasVersion();
        });

        modelBuilder.Entity<Shop>(shop => shop.HasKey(x => x.Id));
        modelBuilder.Entity<AccountEntry>(entry => entry.HasKey(x => x.Id));

        modelBuilder.ApplyOperationConfiguration("operations");
        modelBuilder.ApplyNevoAudit("audit");
    }
}
