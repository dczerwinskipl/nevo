namespace NEvo.Ddd.EntityFramework;

/// <summary>An aggregate still had domain events when its transaction was about to commit. Names types, never values.</summary>
public sealed class UndispatchedDomainEventsException(string message) : InvalidOperationException(message);
