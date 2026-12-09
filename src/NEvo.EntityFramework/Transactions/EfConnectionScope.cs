using System.Data.Common;
using NEvo.Core;

namespace NEvo.EntityFramework.Transactions;

internal sealed class EfConnectionScope(IServiceProvider serviceProvider, EfStoreRegistry registry) : IEfConnectionScope
{
    private readonly IServiceProvider _serviceProvider = Check.Null(serviceProvider);
    private readonly EfStoreRegistry _registry = Check.Null(registry);
    private readonly Dictionary<string, DbConnection> _connections = [];
    private bool _disposed;

    public DbConnection GetConnection(string? storeKey = null)
    {
        var key = EfStoreRegistry.Normalize(storeKey);
        lock (_connections)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_connections.TryGetValue(key, out var existing)) return existing;

            var factory = _registry.Find(storeKey)?.ConnectionFactory
                ?? throw new EfTransactionConfigurationException($"No shared connection is registered for store '{key}'.");
            var connection = factory(_serviceProvider)
                ?? throw new EfTransactionConfigurationException($"The shared connection factory of store '{key}' returned null.");
            _connections[key] = connection;
            return connection;
        }
    }

    public bool HasSharedConnection(string? storeKey = null) => _registry.Find(storeKey)?.ConnectionFactory is not null;

    public async ValueTask DiscardConnectionAsync(string? storeKey = null)
    {
        DbConnection? connection;
        lock (_connections)
        {
            if (!_connections.Remove(EfStoreRegistry.Normalize(storeKey), out connection)) return;
        }

        await DisposeQuietlyAsync(connection);
    }

    public async ValueTask DisposeAsync()
    {
        DbConnection[] connections;
        lock (_connections)
        {
            _disposed = true;
            connections = [.. _connections.Values];
            _connections.Clear();
        }

        foreach (var connection in connections) await DisposeQuietlyAsync(connection);
    }

    private static async ValueTask DisposeQuietlyAsync(DbConnection connection)
    {
        try { await connection.DisposeAsync(); }
        catch { /* a broken connection is being discarded; nothing more to do */ }
    }
}
