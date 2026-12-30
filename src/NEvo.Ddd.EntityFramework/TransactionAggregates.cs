using System.Runtime.CompilerServices;
using NEvo.EntityFramework.Transactions;

namespace NEvo.Ddd.EntityFramework;

/// <summary>
/// The aggregates each transaction has saved. The notes are held by the transaction object itself, so they end with it
/// (D19), whether it commits, rolls back or is used without the transaction engine.
/// </summary>
internal static class TransactionAggregates
{
    private static readonly ConditionalWeakTable<EfTransaction, System.Collections.Generic.HashSet<IDomainEventSource>> Notes = new();

    public static void Note(EfTransaction transaction, IEnumerable<IDomainEventSource> aggregates)
    {
        var noted = Notes.GetValue(transaction, _ => new System.Collections.Generic.HashSet<IDomainEventSource>(ReferenceEqualityComparer.Instance));
        lock (noted)
        {
            noted.UnionWith(aggregates);
        }
    }

    public static IDomainEventSource[] Of(EfTransaction transaction)
    {
        if (!Notes.TryGetValue(transaction, out var noted))
        {
            return [];
        }

        lock (noted)
        {
            return [.. noted];
        }
    }

    public static void Forget(EfTransaction transaction) => Notes.Remove(transaction);
}
