using NEvo.Authorization.Extensibility;
using System.Linq.Expressions;
using System.Reflection;

namespace NEvo.Authorization;

/// <summary>
/// Built-in executor for LINQ-to-objects sources (<c>EnumerableQuery&lt;T&gt;</c>, <c>AsQueryable()</c>). Synchronous
/// <c>Queryable</c> execution inside the call; no bulk operations.
/// </summary>
public sealed class EnumerableQueryExecutor : IAuthorizedQueryExecutor
{
    public bool CanExecute(IQueryProvider provider) => provider is EnumerableQuery;

    public IReadOnlySet<MethodInfo> PassThroughShapeOperators { get; } = new System.Collections.Generic.HashSet<MethodInfo>();

    public bool SupportsBulk => false;

    public UpdateDisjointness ProveUpdateDisjoint<TElement>(
        IQueryable<TElement> source, IReadOnlyList<ProtectedPath> protectedPaths, AuthorizedUpdatePlan<TElement> plan)
        => new UpdateDisjointness.Unprovable("LINQ-to-objects sources support no bulk operations.");

    public Task<List<TElement>> ToListAsync<TElement>(IQueryable<TElement> query, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(query.ToList());
    }

    public Task<TResult> ExecuteScalarAsync<TResult>(IQueryProvider provider, Expression scalarExpression, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(provider.Execute<TResult>(scalarExpression));
    }

    public Task<int> ExecuteDeleteAsync<TElement>(IQueryable<TElement> query, CancellationToken cancellationToken)
        => throw new NotSupportedException("LINQ-to-objects sources support no bulk operations.");

    public Task<int> ExecuteUpdateAsync<TElement>(IQueryable<TElement> query, AuthorizedUpdatePlan<TElement> plan, CancellationToken cancellationToken)
        => throw new NotSupportedException("LINQ-to-objects sources support no bulk operations.");
}
