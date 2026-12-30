using LanguageExt;
using Microsoft.EntityFrameworkCore;
using NEvo.Authorization;
using NEvo.Authorization.EntityFramework;
using NEvo.Core;
using NEvo.Messaging.Context;

namespace Shop.Wallets;

public static class WalletScopes { public static readonly ScopeDimension<Guid> Branch = new("branch"); }

public sealed class ManageWallets : IPermissionDefinition
{ public static PermissionDescriptor Descriptor { get; } = Permission.Define("wallets.manage", "Manage wallets").InGroup("wallets").ScopedBy(WalletScopes.Branch); }

public sealed class WalletBindings : IScopeBindingProvider
{
    public void Configure(ScopeBindingBuilder b) => b.For<Wallet>().Dimension(WalletScopes.Branch, wallet => wallet.BranchId);
}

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

public sealed class WalletNotFoundException(WalletId id) : ResourceNotFoundException($"Wallet {id} not found.");

// Repository: no interface and no class over the DbContext. The DbContext already is one; what a module repeats goes into
// a few extension methods. They load through the permission, so no caller can forget the authorization.
public static class WalletQueries
{
    /// <summary>A tracked wallet. One that the caller may not manage is "not found", like one that does not exist.</summary>
    public static Task<Either<Exception, Wallet>> LoadForChangeAsync(
        this IAuthorizer authorizer, WalletDbContext db, WalletId id, CancellationToken cancellationToken) =>
        authorizer.For<ManageWallets>().Query(db.Wallets)
            .Where(wallet => wallet.Id == id)
            .SingleOrNoneAsync(cancellationToken)
            .RequireSome(() => new WalletNotFoundException(id));

    public static Task<Either<Exception, IReadOnlyList<Wallet>>> FindHoldingAtLeastAsync(
        this IAuthorizer authorizer, WalletDbContext db, Money amount, CancellationToken cancellationToken) =>
        authorizer.For<ManageWallets>().Query(db.Wallets)
            .AsNoTracking()
            .Where(WalletSpecifications.HoldingAtLeast(amount))
            .ToListAsync(cancellationToken);
}
