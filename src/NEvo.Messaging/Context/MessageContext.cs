using NEvo.Core;

namespace NEvo.Messaging.Context;

public class MessageContext(IDictionary<string, string> headers, IServiceProvider serviceProvider) : IMessageContext
{
    private readonly Dictionary<Type, object> _featureCollection = new();

    public MessageContextHeaders Headers { get; } = new MessageContextHeaders(Check.Null(headers));

    public IServiceProvider ServiceProvider { get; } = Check.Null(serviceProvider);

    public T GetFeature<T>() where T : new()
    {
        if (!_featureCollection.TryGetValue(typeof(T), out var feature))
        {
            feature = new T();
            _featureCollection.Add(typeof(T), feature);
        }

        return (T)feature!;
    }

    public void SetFeature<T>(T feature) where T : new()
    {
        _featureCollection[typeof(T)] = feature!;
    }

    internal bool HasFeature<T>() => _featureCollection.ContainsKey(typeof(T));

    public IMessageContext CreateChildContext(IServiceProvider serviceProvider)
    {
        var child = new MessageContext(new Dictionary<string, string>(Headers), serviceProvider);
        foreach (var (type, feature) in _featureCollection)
        {
            if (feature is not INonInheritableMessageContextFeature)
            {
                child._featureCollection[type] = feature;
            }
        }

        return child;
    }
}
