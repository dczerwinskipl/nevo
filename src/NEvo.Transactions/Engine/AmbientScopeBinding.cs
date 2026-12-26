using Microsoft.Extensions.DependencyInjection;

namespace NEvo.Transactions.Engine;

/// <summary>
/// Lets an integration make its own ambient state follow the DI scope a direct unit runs in. Messaging binds a child message
/// context to that scope, so a message dispatched from the unit resolves its handlers there and joins the unit's transaction.
/// Registered by the integration (<c>TryAddEnumerable</c>, singleton); disposing the binding restores the previous state.
/// </summary>
internal interface IAmbientScopeBinder
{
    /// <summary>Binds ambient state to <paramref name="services"/>; null when nothing had to change.</summary>
    IDisposable? Bind(IServiceProvider services);
}

internal static class AmbientScopeBinding
{
    /// <summary>Applies every registered <see cref="IAmbientScopeBinder"/> for <paramref name="services"/>.</summary>
    public static IDisposable Bind(IServiceProvider services)
    {
        var bindings = new List<IDisposable>();
        foreach (var binder in services.GetServices<IAmbientScopeBinder>())
        {
            if (binder.Bind(services) is { } binding)
            {
                bindings.Add(binding);
            }
        }

        return new Restore(bindings);
    }

    private sealed class Restore(List<IDisposable> bindings) : IDisposable
    {
        public void Dispose()
        {
            for (var i = bindings.Count - 1; i >= 0; i--)
            {
                bindings[i].Dispose();
            }
        }
    }
}
