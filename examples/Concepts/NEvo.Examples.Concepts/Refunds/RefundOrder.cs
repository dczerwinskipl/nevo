using LanguageExt;
using NEvo.Messaging.Context;
using static LanguageExt.Prelude;

namespace Shop.Refunds;

public sealed class RefundOrder
{
    public Guid Id { get; init; }
    public Guid ShopId { get; init; }
    public decimal PaidAmount { get; init; }
    public bool RefundApproved { get; private set; }
    public decimal? RefundedAmount { get; private set; }
    public string Note { get; private set; } = "";

    public Either<Exception, Unit> ApproveRefund(decimal amount)
    {
        if (RefundApproved)
            return new MessageRefusedException("refund.already-approved", "The refund was already approved.");
        if (amount <= 0 || amount > PaidAmount)
            return new MessageRefusedException("refund.more-than-paid", "Refund amount exceeds what was paid.");

        RefundApproved = true;
        RefundedAmount = amount;
        return unit;
    }

    public void UpdateNote(string note) => Note = note;
}

public sealed class Shop
{
    public Guid Id { get; init; }
    public string Name { get; private set; } = "";

    public void Rename(string name) => Name = name;
}

public sealed class AccountEntry
{
    public Guid Id { get; init; }
    public Guid ShopId { get; init; }
    public Guid OrderId { get; init; }
    public decimal Amount { get; init; }
}

public sealed class RefundOrderNotFoundException(Guid orderId)
    : ResourceNotFoundException($"Order '{orderId}' was not found.");

public sealed class ShopNotFoundException(Guid shopId)
    : ResourceNotFoundException($"Shop '{shopId}' was not found.");
