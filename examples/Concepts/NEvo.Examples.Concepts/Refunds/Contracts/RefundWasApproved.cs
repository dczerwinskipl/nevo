using NEvo.Messaging.Events;

namespace Shop.Refunds.Contracts;

/// <summary>For other modules: a refund was approved.</summary>
public sealed record RefundWasApproved(Guid ShopId, Guid OrderId, decimal Amount) : Event;
