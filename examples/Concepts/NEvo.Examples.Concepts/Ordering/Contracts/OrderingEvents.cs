using NEvo.Messaging.Events;

// What other modules and services see. A contract takes primitive values and types of its own, never a type of the domain,
// so that the domain can change without a change for the receivers.
namespace Shop.Ordering.Contracts;

public sealed record OrderLineDto(Guid Product, int Quantity);

/// <summary>For everyone: the order is off.</summary>
public sealed record OrderWasCancelled(Guid OrderId) : Event;

/// <summary>For the warehouse: these goods can go back on the shelf.</summary>
public sealed record GoodsReleased(Guid OrderId, IReadOnlyList<OrderLineDto> Lines) : Event;

/// <summary>For the warehouse: a complete order to pack.</summary>
public sealed record OrderWasPlaced(Guid OrderId, Guid CustomerId, IReadOnlyList<OrderLineDto> Lines) : Event;

/// <summary>For the warehouse: the order to pack is now this one.</summary>
public sealed record OrderWasChanged(Guid OrderId, IReadOnlyList<OrderLineDto> Lines) : Event;

/// <summary>For everyone: how much the stock changed, and where it stands now.</summary>
public sealed record StockLevelChanged(Guid ProductId, int Change, int NewLevel) : Event;
