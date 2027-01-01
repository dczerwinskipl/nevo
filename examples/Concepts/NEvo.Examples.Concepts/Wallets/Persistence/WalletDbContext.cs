using Microsoft.EntityFrameworkCore;
using Shop.Wallets.Domain;

namespace Shop.Wallets.Persistence;

public sealed class WalletDbContext(DbContextOptions<WalletDbContext> options) : DbContext(options)
{
    public DbSet<Wallet> Wallets => Set<Wallet>();

    protected override void ConfigureConventions(ModelConfigurationBuilder builder) =>
        builder.ConvertTypedIds(typeof(Wallet).Assembly);

    protected override void OnModelCreating(ModelBuilder model) =>
        model.Entity<Wallet>(wallet =>
        {
            wallet.Property(w => w.Id).ValueGeneratedNever();
            wallet.Property(w => w.BranchId);
            // Without it, two transfers at the same time would overwrite each other's balance.
            wallet.Property(w => w.Version).IsConcurrencyToken();
            wallet.ComplexProperty(w => w.Balance, money =>
            {
                money.Property(m => m.Amount);
                money.Property(m => m.Currency);
            });
        });
}
