namespace NEvo.Messaging.Cqrs.Queries;

/// <summary>
/// Non-generic marker implemented by <see cref="Query{TResult}"/> so policy and inbox checks can recognise a query
/// with a single type test instead of generic-type reflection.
/// </summary>
public interface IQuery : IMessage;
