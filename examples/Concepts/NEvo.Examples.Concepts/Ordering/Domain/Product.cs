using LanguageExt;
using NEvo.Ddd;
using static LanguageExt.Prelude;

namespace Shop.Ordering.Domain;

/// <summary>Goods came in (a positive quantity) or went out (a negative one).</summary>
public sealed record StockMoved(Guid Product, int Quantity, int NewLevel) : IDomainEvent;

public sealed class Product(Guid id) : AggregateRoot<Guid>(id)
{
    public int Level { get; private set; }

    public Either<Refusal, Unit> Move(int quantity)
    {
        if (Level + quantity < 0)
        {
            return new Refusal("stock.not-enough", "There is not enough stock.");
        }

        Level += quantity;
        Raise(new StockMoved(Id, quantity, Level));
        return unit;
    }
}
