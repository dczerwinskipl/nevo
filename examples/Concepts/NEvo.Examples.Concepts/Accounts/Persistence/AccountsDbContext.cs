using Microsoft.EntityFrameworkCore;
using Shop.Accounts.Domain;

namespace Shop.Accounts.Persistence;

public sealed class AccountsDbContext(DbContextOptions<AccountsDbContext> options) : DbContext(options)
{
    public DbSet<AccountEntry> AccountEntries => Set<AccountEntry>();

    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<AccountEntry>(entry => entry.HasKey(x => x.Id));
}
