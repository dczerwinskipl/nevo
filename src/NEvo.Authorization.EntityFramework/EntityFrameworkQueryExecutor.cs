using NEvo.Authorization.Extensibility;
using System.Linq.Expressions;
using System.Reflection;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Query;

namespace NEvo.Authorization;

/// <summary>
/// Executor for EF Core sources (<see cref="IAsyncQueryProvider"/>). Every call buffers its result and disposes the
/// enumerator (reader and command) before the returned task completes, also on exception and on cancellation.
/// <see cref="ProveUpdateDisjoint{TElement}"/> proves bulk updates against the relational model of the source itself.
/// </summary>
public sealed class EntityFrameworkQueryExecutor : IAuthorizedQueryExecutor
{
    private static readonly string[] PassThroughNames =
    [
        nameof(EntityFrameworkQueryableExtensions.AsNoTracking),
        nameof(EntityFrameworkQueryableExtensions.AsNoTrackingWithIdentityResolution),
        nameof(EntityFrameworkQueryableExtensions.AsTracking),
        "AsSplitQuery",
        "AsSingleQuery",
        nameof(EntityFrameworkQueryableExtensions.Include),
        nameof(EntityFrameworkQueryableExtensions.ThenInclude),
        nameof(EntityFrameworkQueryableExtensions.TagWith)
    ];

    public bool CanExecute(IQueryProvider provider) => provider is IAsyncQueryProvider;

    public IReadOnlySet<MethodInfo> PassThroughShapeOperators { get; } = new[] { typeof(EntityFrameworkQueryableExtensions), typeof(RelationalQueryableExtensions) }
        .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Static))
        .Where(m => PassThroughNames.Contains(m.Name) && m.IsGenericMethodDefinition)
        .ToHashSet();

    public bool SupportsBulk => true;

    public UpdateDisjointness ProveUpdateDisjoint<TElement>(
        IQueryable<TElement> source, IReadOnlyList<ProtectedPath> protectedPaths, AuthorizedUpdatePlan<TElement> plan)
        => RelationalUpdateProof.Prove(source, protectedPaths, plan);

    public async Task<List<TElement>> ToListAsync<TElement>(IQueryable<TElement> query, CancellationToken cancellationToken)
    {
        var rows = new List<TElement>();
        await using var enumerator = query.AsAsyncEnumerable().GetAsyncEnumerator(cancellationToken);
        while (await enumerator.MoveNextAsync().ConfigureAwait(false))
        {
            cancellationToken.ThrowIfCancellationRequested();
            rows.Add(enumerator.Current);
        }

        return rows;
    }

    public Task<TResult> ExecuteScalarAsync<TResult>(IQueryProvider provider, Expression scalarExpression, CancellationToken cancellationToken)
        => provider is IAsyncQueryProvider async
            ? async.ExecuteAsync<Task<TResult>>(scalarExpression, cancellationToken)
            : throw new NotSupportedException($"'{provider.GetType().FullName}' is not an EF Core query provider.");

    public Task<int> ExecuteDeleteAsync<TElement>(IQueryable<TElement> query, CancellationToken cancellationToken)
        => query.ExecuteDeleteAsync(cancellationToken);

    public Task<int> ExecuteUpdateAsync<TElement>(IQueryable<TElement> query, AuthorizedUpdatePlan<TElement> plan, CancellationToken cancellationToken)
    {
        Action<UpdateSettersBuilder<TElement>> setters = builder =>
        {
            var visitor = new SetterVisitor<TElement>(builder);
            foreach (var assignment in plan.Assignments)
                assignment.Accept(visitor);
        };

        return query.ExecuteUpdateAsync(setters, cancellationToken);
    }

    /// <summary>Translates both setter forms one-to-one onto <c>UpdateSettersBuilder&lt;T&gt;.SetProperty</c>.</summary>
    private sealed class SetterVisitor<T>(UpdateSettersBuilder<T> builder) : IAuthorizedAssignmentVisitor<T, int>
    {
        public int VisitConstant<TProperty>(Expression<Func<T, TProperty>> target, TProperty value)
        {
            builder.SetProperty(target, value);
            return 0;
        }

        public int VisitComputed<TProperty>(Expression<Func<T, TProperty>> target, Expression<Func<T, TProperty>> value)
        {
            builder.SetProperty(target, value);
            return 0;
        }
    }
}
