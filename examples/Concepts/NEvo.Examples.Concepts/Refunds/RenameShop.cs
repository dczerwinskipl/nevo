using LanguageExt;
using Microsoft.EntityFrameworkCore;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Commands;
using static LanguageExt.Prelude;

namespace Shop.Refunds;

public sealed record RenameShop(Guid ShopId, string Name) : Command;

public sealed class RenameShopHandler(RefundsDbContext db) : ICommandHandler<RenameShop>
{
    public async Task<Either<Exception, Unit>> HandleAsync(
        RenameShop command, IMessageContext context, CancellationToken cancellationToken)
    {
        var shop = await db.Shops.SingleOrDefaultAsync(x => x.Id == command.ShopId, cancellationToken);
        if (shop is null)
            return new ShopNotFoundException(command.ShopId);

        shop.Rename(command.Name);
        await db.SaveChangesAsync(cancellationToken);
        return unit;
    }
}
