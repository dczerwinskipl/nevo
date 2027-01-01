namespace Shop.Accounts.Domain;

/// <summary>A line of the accounts. It records what happened and has no rule to guard.</summary>
public sealed class AccountEntry
{
    public Guid Id { get; init; }
    public Guid ShopId { get; init; }
    public Guid OrderId { get; init; }
    public decimal Amount { get; init; }
}
