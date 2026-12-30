namespace NEvo.Ddd;

/// <summary>The object through which an aggregate is loaded and changed. State-based or event-sourced.</summary>
public interface IAggregateRoot<TId> : IEntity<TId> where TId : notnull;
