namespace Shop.Refunds.Domain;

/// <summary>A shop has no rule of its own, so it stays a plain entity.</summary>
public sealed class Shop
{
    public Guid Id { get; init; }
    public string Name { get; private set; } = "";

    public void Rename(string name) => Name = name;
}
