namespace NEvo.Ddd;

/// <summary>
/// One store whose aggregates the check for undispatched domain events sees. The package of the check registers it and the
/// package of the dispatcher looks for it.
/// </summary>
internal sealed record DomainEventCheckedStore(Type StoreType);
