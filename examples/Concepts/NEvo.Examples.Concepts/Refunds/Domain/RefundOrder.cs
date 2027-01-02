using LanguageExt;
using NEvo.Ddd;
using static LanguageExt.Prelude;

namespace Shop.Refunds.Domain;

/// <summary>A refund of an order was approved. Private to Refunds.</summary>
public sealed record RefundApproved(Guid ShopId, Guid OrderId, decimal Amount) : IDomainEvent;

public static class RefundRefusals
{
    public static readonly Refusal AlreadyApproved = new("refund.already-approved", "The refund was already approved.");
    public static readonly Refusal InvalidAmount = new("refund.invalid-amount", "Refund amount must be positive.");
    public static readonly Refusal MoreThanPaid = new("refund.more-than-paid", "Refund amount exceeds what was paid.");
}

/// <summary>A paid order whose money may be given back once. It decides, and it says what happened.</summary>
public sealed class RefundOrder : AggregateRoot<Guid>
{
    // For persistence.
    private RefundOrder()
    {
    }

    private RefundOrder(Guid id, Guid shopId, decimal paidAmount) : base(id)
    {
        ShopId = shopId;
        PaidAmount = paidAmount;
    }

    public Guid ShopId { get; private set; }

    public decimal PaidAmount { get; private set; }

    public bool IsRefundApproved { get; private set; }

    public decimal? RefundedAmount { get; private set; }

    public string Note { get; private set; } = "";

    public static RefundOrder Paid(Guid id, Guid shopId, decimal paidAmount) => new(id, shopId, paidAmount);

    public Either<Refusal, Unit> ApproveRefund(decimal amount)
    {
        if (IsRefundApproved)
        {
            return RefundRefusals.AlreadyApproved;
        }

        if (amount <= 0)
        {
            return RefundRefusals.InvalidAmount;
        }

        if (amount > PaidAmount)
        {
            return RefundRefusals.MoreThanPaid;
        }

        IsRefundApproved = true;
        RefundedAmount = amount;
        Raise(new RefundApproved(ShopId, Id, amount));
        return unit;
    }

    public void UpdateNote(string note) => Note = note;
}
