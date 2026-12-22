using System.Collections.Concurrent;
using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NEvo.Core;

namespace NEvo.EntityFramework.Transactions;

public sealed class EfTransactionBuilder
{
    private readonly EfStoreRegistry _registry;
    private readonly IServiceCollection? _services;

    internal EfTransactionBuilder(EfStoreRegistry registry, IServiceCollection? services = null)
    {
        _registry = registry;
        _services = services;
    }

    public EfTransactionBuilder AddDbContext<TDbContext>(string? storeKey = null)
        where TDbContext : DbContext => AddDbContext<TDbContext>(storeKey, installOwnershipInterceptor: true);

    /// <param name="installOwnershipInterceptor">
    /// False only for a consumer that installs its own transaction guard in its single options configuration and rejects any
    /// additional <c>ConfigureDbContext</c> (NEvo.Iam until it moves to the generic guard).
    /// </param>
    internal EfTransactionBuilder AddDbContext<TDbContext>(string? storeKey, bool installOwnershipInterceptor)
        where TDbContext : DbContext
    {
        _registry.AddDbContext(typeof(TDbContext), storeKey);
        if (!installOwnershipInterceptor)
        {
            return this;
        }

        // Commit ownership: every enlisted context rejects a begin, commit or rollback the coordinator did not issue.
        _services?.ConfigureDbContext<TDbContext>(options => options.AddInterceptors(EfCommitOwnershipInterceptor.Instance));
        return this;
    }

    public EfTransactionBuilder AddSharedConnection(
        Func<IServiceProvider, DbConnection> connectionFactory,
        string? storeKey = null)
    {
        _registry.AddSharedConnection(Check.Null(connectionFactory), storeKey);
        return this;
    }
}

internal sealed class EfStoreDescriptor(string key)
{
    private readonly List<Type> _contextTypes = [];

    public string Key { get; } = key;
    public Func<IServiceProvider, DbConnection>? ConnectionFactory { get; set; }

    public IReadOnlyList<Type> ContextTypes
    {
        get { lock (_contextTypes) { return _contextTypes.ToArray(); } }
    }

    public void AddContextType(Type type)
    {
        lock (_contextTypes)
        {
            if (!_contextTypes.Contains(type)) _contextTypes.Add(type);
        }
    }
}

/// <summary>Singleton, registration-time store metadata (additive across all registration calls).</summary>
internal sealed class EfStoreRegistry
{
    private readonly ConcurrentDictionary<string, EfStoreDescriptor> _stores = new();
    private readonly ConcurrentDictionary<Type, string> _contextStores = new();

    public static string Normalize(string? storeKey) => storeKey ?? string.Empty;

    /// <summary>The normalized store key a context type is registered under; null when it is not registered.</summary>
    public string? FindStoreKey(Type contextType) => _contextStores.TryGetValue(contextType, out var key) ? key : null;

    public EfStoreDescriptor? Find(string? storeKey) =>
        _stores.TryGetValue(Normalize(storeKey), out var store) ? store : null;

    public void AddDbContext(Type contextType, string? storeKey)
    {
        var key = Normalize(storeKey);
        var existing = _contextStores.GetOrAdd(contextType, key);
        if (existing != key)
            throw new EfTransactionConfigurationException(
                $"DbContext '{contextType.Name}' is already registered for store '{existing}' and cannot also be registered for store '{key}'.");

        _stores.GetOrAdd(key, static k => new EfStoreDescriptor(k)).AddContextType(contextType);
    }

    public void AddSharedConnection(Func<IServiceProvider, DbConnection> factory, string? storeKey)
    {
        var store = _stores.GetOrAdd(Normalize(storeKey), static k => new EfStoreDescriptor(k));
        store.ConnectionFactory ??= factory; // TryAdd semantics: first registration wins
    }
}
