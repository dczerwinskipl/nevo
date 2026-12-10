namespace NEvo.Messaging.Context;

public interface IMessageContext
{
    MessageContextHeaders Headers { get; }
    Option<string> CorrelationId => Headers.CorrelationId;
    Option<string> CausationId => Headers.CausationId;
    IServiceProvider ServiceProvider { get; }

    T GetFeature<T>() where T : new();
    void SetFeature<T>(T feature) where T : new();

    /// <summary>
    /// Creates an isolated child context: copied headers, bound to <paramref name="serviceProvider"/>,
    /// inheritable features copied (features implementing <see cref="INonInheritableMessageContextFeature"/> are excluded).
    /// </summary>
    IMessageContext CreateChildContext(IServiceProvider serviceProvider);
}
