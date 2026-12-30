namespace NEvo.Ddd;

/// <summary>
/// Says that the check for undispatched domain events is registered. The package of the check registers it and the
/// package of the dispatcher looks for it, so the two do not reference each other (D18).
/// </summary>
internal interface IDomainEventCheckMarker;
