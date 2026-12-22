using NEvo.Authorization.Extensibility;
using System.Linq.Expressions;
using System.Reflection;

namespace NEvo.Authorization.TestExecutor;

/// <summary>An executor in a separate assembly: it receives plans only through the public visitor and cannot alter them.</summary>
public sealed class RecordingExecutor : IAuthorizedQueryExecutor
{
    public bool CanExecute(IQueryProvider provider) => provider is SpyQueryProvider;

    public System.Collections.Generic.HashSet<MethodInfo> PassThrough { get; } = [];

    public IReadOnlySet<MethodInfo> PassThroughShapeOperators => PassThrough;

    public bool SupportsBulk => true;

    /// <summary>The proof to return; the default is <c>Proven</c>.</summary>
    public Func<IReadOnlyList<ProtectedPath>, UpdateDisjointness> Proof { get; set; } = _ => new UpdateDisjointness.Proven();

    public List<string> Updates { get; } = [];

    public int ProofCalls { get; private set; }

    public int DeleteCalls { get; private set; }

    public UpdateDisjointness ProveUpdateDisjoint<TElement>(
        IQueryable<TElement> source, IReadOnlyList<ProtectedPath> protectedPaths, AuthorizedUpdatePlan<TElement> plan)
    {
        ProofCalls++;
        return Proof(protectedPaths);
    }

    public Task<List<TElement>> ToListAsync<TElement>(IQueryable<TElement> query, CancellationToken cancellationToken)
        => Task.FromResult(query.ToList());

    public Task<TResult> ExecuteScalarAsync<TResult>(IQueryProvider provider, Expression scalarExpression, CancellationToken cancellationToken)
        => Task.FromResult(provider.Execute<TResult>(scalarExpression));

    public Task<int> ExecuteDeleteAsync<TElement>(IQueryable<TElement> query, CancellationToken cancellationToken)
    {
        DeleteCalls++;
        return Task.FromResult(query.Count());
    }

    public Task<int> ExecuteUpdateAsync<TElement>(IQueryable<TElement> query, AuthorizedUpdatePlan<TElement> plan, CancellationToken cancellationToken)
    {
        var visitor = new RecordingVisitor<TElement>();
        foreach (var assignment in plan.Assignments)
            Updates.Add(assignment.Accept(visitor));
        return Task.FromResult(query.Count());
    }

    private sealed class RecordingVisitor<T> : IAuthorizedAssignmentVisitor<T, string>
    {
        public string VisitConstant<TProperty>(Expression<Func<T, TProperty>> target, TProperty value)
            => $"const {target.Body} = {value} ({typeof(TProperty).Name})";

        public string VisitComputed<TProperty>(Expression<Func<T, TProperty>> target, Expression<Func<T, TProperty>> value)
            => $"computed {target.Body} = {value.Body} ({typeof(TProperty).Name})";
    }
}
