namespace NEvo.Ddd;

/// <summary>An object with an identity. Optional: nothing in NEvo asks for it except <see cref="IAggregateRoot{TId}"/>.</summary>
public interface IEntity<TId> where TId : notnull
{
    /// <summary>The identity of the object.</summary>
    TId Id { get; }
}
