using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using NEvo.Core;

namespace NEvo.Transactions.Extensibility;

public enum ExecutionScopeKind
{
    /// <summary>Every <see cref="ITransactionalExecutor"/> call, every Messaging boundary decision and every message chain.</summary>
    Operation = 0,

    /// <summary>One attempt of an owned transaction, created only by the engine's retry loop.</summary>
    Attempt = 1
}

/// <summary>
/// A node of the execution scope tree the transaction engine maintains for the current execution. Libraries read it through
/// <see cref="IExecutionScopeAccessor.Current"/>; application code never needs it.
/// </summary>
public interface IExecutionScope
{
    Guid ScopeId { get; }
    string? Name { get; }
    ExecutionScopeKind Kind { get; }
    IExecutionScope? Parent { get; }
    IExecutionScope Root { get; }

    /// <summary>RequiresNew, Suppress with an active transaction, or a fresh attempt scope: the parent transaction is not visible.</summary>
    bool IsIsolated { get; }

    /// <summary>Operation: the transaction opened by this scope.</summary>
    ITransactionBoundary? OwnedTransaction { get; }

    /// <summary>The transaction visible in this scope while it runs: owned, joined or inherited from a non-isolated parent.</summary>
    ITransactionBoundary? ActiveTransaction { get; }

    /// <summary>Attempt: the transaction opened directly inside the attempt, which a retry re-executes.</summary>
    ITransactionBoundary? BoundaryTransaction { get; }

    /// <summary>Attempt: 1..n; Operation: 0.</summary>
    int AttemptNumber { get; }

    /// <summary>Thread-safe typed bag for library data attached to this scope.</summary>
    ExecutionItems Items { get; }
}

/// <summary>Thread-safe typed bag of per-scope library data.</summary>
public sealed class ExecutionItems
{
    private readonly ConcurrentDictionary<Type, object> _items = new();

    public T GetOrAdd<T>(Func<T> factory) where T : class
    {
        Check.Null(factory);
        return (T)_items.GetOrAdd(typeof(T), _ => factory());
    }

    public bool TryGet<T>([NotNullWhen(true)] out T? value) where T : class
    {
        if (_items.TryGetValue(typeof(T), out var item))
        {
            value = (T)item;
            return true;
        }

        value = null;
        return false;
    }

    public void Set<T>(T? value) where T : class
    {
        if (value is null)
        {
            _items.TryRemove(typeof(T), out _);
        }
        else
        {
            _items[typeof(T)] = value;
        }
    }
}

public interface IExecutionScopeAccessor
{
    IExecutionScope? Current { get; }
}
