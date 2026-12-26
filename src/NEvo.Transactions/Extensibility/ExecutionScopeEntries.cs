using NEvo.Core;

namespace NEvo.Transactions.Extensibility;

/// <summary>Library data attached to an execution scope through <see cref="ExecutionScopeEntries{T}"/>.</summary>
public interface IExecutionScopeEntry
{
    /// <summary>The entry's own execution (for example an open audited operation) is in progress.</summary>
    bool IsOpen { get; }
}

/// <summary>
/// Typed, thread-safe per-scope entry lists. An entry lives in the <see cref="IExecutionScope.Items"/> of the scope that was
/// current when it was attached; the entries visible to a flow are found by walking from the current scope to its parents.
/// Parallel flows of one scope may attach concurrently.
/// </summary>
public static class ExecutionScopeEntries<T> where T : class, IExecutionScopeEntry
{
    /// <summary>Attaches <paramref name="entry"/> to the current execution scope; false when there is none.</summary>
    public static bool Attach(IExecutionScopeAccessor accessor, T entry)
    {
        Check.Null(accessor);
        Check.Null(entry);
        if (accessor.Current is not { } scope)
        {
            return false;
        }

        scope.Items.GetOrAdd(() => new Bag()).Add(entry);
        return true;
    }

    /// <summary>The entries visible from the current scope: innermost scope first, newest entry first.</summary>
    public static IEnumerable<T> Visible(IExecutionScopeAccessor? accessor)
    {
        for (var scope = accessor?.Current; scope is not null; scope = scope.Parent)
        {
            var snapshot = In(scope);
            for (var i = snapshot.Count - 1; i >= 0; i--)
            {
                yield return snapshot[i];
            }
        }
    }

    /// <summary>The innermost visible entry that is open and matches <paramref name="predicate"/> (default: any).</summary>
    public static T? Innermost(IExecutionScopeAccessor? accessor, Func<T, bool>? predicate = null)
        => Visible(accessor).FirstOrDefault(e => e.IsOpen && (predicate is null || predicate(e)));

    /// <summary>A snapshot of the entries attached to exactly <paramref name="scope"/>, oldest first (for observers).</summary>
    public static IReadOnlyList<T> In(IExecutionScope scope)
    {
        Check.Null(scope);
        return scope.Items.TryGet<Bag>(out var bag) ? bag.Snapshot() : [];
    }

    private sealed class Bag
    {
        private readonly List<T> _entries = [];

        public void Add(T entry)
        {
            lock (_entries)
            {
                _entries.Add(entry);
            }
        }

        public IReadOnlyList<T> Snapshot()
        {
            lock (_entries)
            {
                return [.. _entries];
            }
        }
    }
}
