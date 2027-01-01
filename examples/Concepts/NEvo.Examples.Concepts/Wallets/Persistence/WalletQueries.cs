using LanguageExt;
using Microsoft.EntityFrameworkCore;
using NEvo.Authorization;
using NEvo.Authorization.EntityFramework;
using NEvo.Core;
using NEvo.Messaging.Context;
using Shop.Wallets.Authorization;
using Shop.Wallets.Domain;

namespace Shop.Wallets.Persistence;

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
