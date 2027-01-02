using LanguageExt;
using NEvo.Ddd;
using static LanguageExt.Prelude;

namespace Shop.Ordering.Domain;

public sealed record OrderLine(Guid Product, int Quantity);

public sealed record OrderPlaced(Guid Order, Guid Customer) : IDomainEvent;
public sealed record LineAdded(Guid Order, Guid Product, int Quantity) : IDomainEvent;
public sealed record ProductRemoved(Guid Order, Guid Product) : IDomainEvent;
public sealed record OrderCancelled(Guid Order) : IDomainEvent;

public sealed class Order : AggregateRoot<Guid>
{
    private readonly List<OrderLine> _lines = [];

    private Order(Guid id) : base(id)
    {
    }

    public IReadOnlyList<OrderLine> Lines => _lines.AsReadOnly();

    public bool IsCancelled { get; private set; }

    // Lines are added only while the order is placed, so LineAdded always travels with OrderPlaced.
    public static Either<Refusal, Order> Place(Guid id, Guid customer, IReadOnlyList<OrderLine> lines)
    {
        if (lines.Count == 0)
        {
            return new Refusal("order.without-lines", "An order needs at least one line.");
        }

        if (lines.Any(line => line.Quantity <= 0))
        {
            return new Refusal("order.quantity-not-positive", "The quantity of a line must be positive.");
        }

        var order = new Order(id);
        order.Raise(new OrderPlaced(id, customer));
        foreach (var line in lines)
        {
            order.AddLine(line);
        }

        return order;
    }

    public Either<Refusal, Unit> RemoveProduct(Guid product)
    {
        if (IsCancelled)
        {
            return new Refusal("order.cancelled", "The order is cancelled already.");
        }

        if (_lines.All(line => line.Product != product))
        {
            return new Refusal("order.product-not-ordered", "The product is not in the order.");
        }

        if (_lines.All(line => line.Product == product))
        {
            return new Refusal("order.without-lines", "An order needs at least one line.");
        }

        _lines.RemoveAll(line => line.Product == product);
        Raise(new ProductRemoved(Id, product));
        return unit;
    }

    public Either<Refusal, Unit> Cancel()
    {
        if (IsCancelled)
        {
            return new Refusal("order.cancelled", "The order is cancelled already.");
        }

        IsCancelled = true;
        Raise(new OrderCancelled(Id));
        return unit;
    }

    private void AddLine(OrderLine line)
    {
        _lines.Add(line);
        Raise(new LineAdded(Id, line.Product, line.Quantity));
    }
}
