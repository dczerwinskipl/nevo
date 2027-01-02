using LanguageExt;
using Microsoft.EntityFrameworkCore;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Commands;
using Shop.Refunds.Persistence;
using static LanguageExt.Prelude;

namespace Shop.Refunds.UseCases;

public sealed record RenameShop(Guid ShopId, string Name) : Command;

public sealed class ShopNotFoundException(Guid shopId)
    : ResourceNotFoundException($"Shop '{shopId}' was not found.");

public sealed class RenameShopHandler(RefundsDbContext db) : ICommandHandler<RenameShop>
{
    public async Task<Either<Exception, Unit>> HandleAsync(
        RenameShop command, IMessageContext context, CancellationToken cancellationToken)
    {
        var shop = await db.Shops.SingleOrDefaultAsync(x => x.Id == command.ShopId, cancellationToken);
        if (shop is null)
        {
            return new ShopNotFoundException(command.ShopId);
        }

        shop.Rename(command.Name);
        await db.SaveChangesAsync(cancellationToken);
        return unit;
    }
}
