namespace NEvo.Messaging.Context;

/// <summary>
/// Marks a message context feature that must not be copied to child contexts
/// created by <see cref="IMessageContext.CreateChildContext"/> (e.g. the transaction execution feature).
/// </summary>
public interface INonInheritableMessageContextFeature
{
}
