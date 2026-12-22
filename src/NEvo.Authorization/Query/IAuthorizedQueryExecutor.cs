using System.Linq.Expressions;
using System.Reflection;

using NEvo.Authorization;

namespace NEvo.Authorization.Extensibility;

/// <summary>
/// Extension point: one executor per query provider, selected by <c>source.Provider</c>. Third-party executors are
/// trusted code, like a query provider.
/// <para>
/// CONTRACT: the returned task completes only after full materialization (rows buffered into a <see cref="List{T}"/>,
/// the scalar or the row count read) AND disposal of every reader, command and enumerator, including on exception and
/// on cancellation. An executor never returns a lazy sequence and never retains an expression. Provider and database
/// errors may be thrown; the authorized query returns them as <c>Left</c>.
/// </para>
/// </summary>
public interface IAuthorizedQueryExecutor
{
    bool CanExecute(IQueryProvider provider);

    /// <summary>Provider operators that do not change row membership (EF: AsNoTracking, Include, ThenInclude, TagWith, ...).</summary>
    IReadOnlySet<MethodInfo> PassThroughShapeOperators { get; }

    /// <summary>
    /// Model-aware, I/O-free proof that no assignment target can change any protected path, against the ACTUAL
    /// mapping of <paramref name="source"/>. Return <see cref="UpdateDisjointness.Proven"/> only for a real proof;
    /// otherwise <see cref="UpdateDisjointness.Overlap"/> or <see cref="UpdateDisjointness.Unprovable"/>. An exception
    /// is treated as <see cref="UpdateDisjointness.Unprovable"/>. Only <c>Proven</c> lets <c>ExecuteUpdateAsync</c> run.
    /// </summary>
    UpdateDisjointness ProveUpdateDisjoint<TElement>(
        IQueryable<TElement> source, IReadOnlyList<ProtectedPath> protectedPaths, AuthorizedUpdatePlan<TElement> plan);

    Task<List<TElement>> ToListAsync<TElement>(IQueryable<TElement> query, CancellationToken cancellationToken);

    Task<TResult> ExecuteScalarAsync<TResult>(IQueryProvider provider, Expression scalarExpression, CancellationToken cancellationToken);

    bool SupportsBulk { get; }

    Task<int> ExecuteDeleteAsync<TElement>(IQueryable<TElement> query, CancellationToken cancellationToken);

    /// <summary>Executes the plan exactly as given (translate each assignment via <c>Accept(visitor)</c>).</summary>
    Task<int> ExecuteUpdateAsync<TElement>(IQueryable<TElement> query, AuthorizedUpdatePlan<TElement> plan, CancellationToken cancellationToken);
}

/// <summary>
/// A complete member-access path read by a binding or kind-2 condition of (permission, T). Segment 0 is rooted at the
/// resource parameter; each further segment is rooted at a nested lambda parameter ranging over the previous segment's
/// (collection) navigation, e.g. <c>[i =&gt; i.Lines, l =&gt; l.Product.CategoryId]</c>. Executors must resolve EVERY step.
/// </summary>
public sealed class ProtectedPath
{
    private ProtectedPath(IReadOnlyList<LambdaExpression> segments, string? reason, string origin)
    {
        Segments = segments;
        UnanalyzableReason = reason;
        Origin = origin;
    }

    /// <summary>Empty when unanalyzable.</summary>
    public IReadOnlyList<LambdaExpression> Segments { get; }

    /// <summary>Whole-entity use, additional root or unbound nested lambda; <c>null</c> when analyzable.</summary>
    public string? UnanalyzableReason { get; }

    public bool IsUnanalyzable => UnanalyzableReason is not null;

    /// <summary>For example "binding company of Invoice" or "condition #2 of (invoices.update, Invoice)".</summary>
    public string Origin { get; }

    internal static ProtectedPath Of(IEnumerable<LambdaExpression> segments, string origin)
        => new(segments.ToArray(), null, origin);

    internal static ProtectedPath Unanalyzable(string reason, string origin)
        => new([], reason, origin);

    public override string ToString()
        => IsUnanalyzable ? $"<unanalyzable: {UnanalyzableReason}>" : string.Join(" → ", Segments.Select(s => s.ToString()));
}

public abstract record UpdateDisjointness
{
    private protected UpdateDisjointness()
    {
    }

    public sealed record Proven : UpdateDisjointness;

    /// <param name="Column">"schema.table.column"</param>
    public sealed record Overlap(ProtectedPath Protected, LambdaExpression Target, string Column) : UpdateDisjointness;

    public sealed record Unprovable(string Reason) : UpdateDisjointness;
}
