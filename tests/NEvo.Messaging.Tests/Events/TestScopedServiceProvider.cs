using Microsoft.Extensions.DependencyInjection;

namespace NEvo.Messaging.Tests.Events;

/// <summary>Minimal scope-aware provider: each instance caches its own scoped services; scopes get a fresh instance.</summary>
internal sealed class TestScopedServiceProvider(Dictionary<Type, Func<IServiceProvider, object>> scopedFactories) : IServiceProvider, IServiceScopeFactory
{
    private readonly Dictionary<Type, object> _instances = new();

    public object? GetService(Type serviceType)
    {
        if (serviceType == typeof(IServiceScopeFactory))
        {
            return this;
        }

        if (serviceType == typeof(IEnumerable<NEvo.Messaging.Handling.MessageProcessingHandlerMiddlewareConfig>) && !scopedFactories.ContainsKey(serviceType))
        {
            return Array.Empty<NEvo.Messaging.Handling.MessageProcessingHandlerMiddlewareConfig>();
        }

        lock (_instances)
        {
            if (_instances.TryGetValue(serviceType, out var existing))
            {
                return existing;
            }

            if (scopedFactories.TryGetValue(serviceType, out var factory))
            {
                return _instances[serviceType] = factory(this);
            }
        }

        return null;
    }

    public IServiceScope CreateScope() => new Scope(new TestScopedServiceProvider(scopedFactories));

    private sealed class Scope(IServiceProvider provider) : IServiceScope
    {
        public IServiceProvider ServiceProvider { get; } = provider;

        public void Dispose()
        {
        }
    }
}
