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
        where TDbContext : DbContext
    {
        _registry.AddDbContext(typeof(TDbContext), storeKey);

        // Commit ownership and entity versions: every enlisted context rejects a begin, commit or rollback the coordinator did
        // not issue, and maintains the shadow Version token for entities that opted in with HasVersion().
        _services?.ConfigureDbContext<TDbContext>(options =>
            options.AddInterceptors(EfCommitOwnershipInterceptor.Instance, EntityVersionInterceptor.Instance));
        return this;
    }

    public EfTransactionBuilder AddSharedConnection(
        Func<IServiceProvider, DbConnection> connectionFactory,
        string? storeKey = null)
    {
        _registry.AddSharedConnection(Check.Null(connectionFactory), storeKey);
        return this;
    }

    /// <summary>
    /// Also calls a database error transient when <paramref name="rule"/> says so. Several rules can be added, also by several
    /// calls of <c>AddEntityFrameworkTransactions</c>; one yes is enough. The rules hold for every store of the application.
    /// </summary>
    /// <remarks>
    /// The <c>ITransactionProvider</c> asks the rules about every <see cref="DbException"/> of a failure that was rolled back, also
    /// one inside the <see cref="InvalidOperationException"/> that the execution strategy of EF Core throws. So <c>/dispatch</c>
    /// answers <c>unavailable</c>, and a transaction with retries enabled is tried again.
    /// </remarks>
    public EfTransactionBuilder TreatAsTransient(Func<DbException, bool> rule)
    {
        _registry.AddTransientRule(Check.Null(rule));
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

    private readonly List<Func<DbException, bool>> _transientRules = [];

    public void AddTransientRule(Func<DbException, bool> rule)
    {
        lock (_transientRules) { _transientRules.Add(rule); }
    }

    public bool IsTransientByRule(DbException exception)
    {
        Func<DbException, bool>[] rules;
        lock (_transientRules) { rules = [.. _transientRules]; }

        return rules.Any(rule => rule(exception));
    }

    public static string Normalize(string? storeKey) => storeKey ?? string.Empty;

    /// <summary>The normalized store key a context type is registered under; null when it is not registered.</summary>
    public string? FindStoreKey(Type contextType) => _contextStores.TryGetValue(contextType, out var key) ? key : null;

    /// <summary>Every context type registered for any store.</summary>
    public IReadOnlyCollection<Type> ContextTypes => [.. _contextStores.Keys];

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
