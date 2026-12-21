using NEvo.Core;

using System.Linq.Expressions;
using System.Numerics;
using System.Reflection;

namespace NEvo.Authorization;

/// <summary>The unfiltered source of a recipe together with everything needed to authorize it for one snapshot.</summary>
internal abstract class RecipeRoot
{
    public abstract IQueryable Source { get; }

    public abstract IQueryable<T> Build<T>(AccessSnapshot snapshot, ParameterExpression parameter, Expression body);

    public abstract IReadOnlyList<ProtectedPath> ProtectedPaths();
}

internal sealed class RecipeRoot<TRoot>(IQueryable<TRoot> source, PermissionDescriptor permission, ResourceBindings<TRoot>? bindings) : RecipeRoot
{
    public override IQueryable Source => source;

    /// <summary>Where(P) on the root first, then the spliced shapes.</summary>
    public override IQueryable<T> Build<T>(AccessSnapshot snapshot, ParameterExpression parameter, Expression body)
    {
        var predicate = PredicateComposer.For(snapshot, permission, bindings).Expression;
        var authorized = source.Where(predicate);
        var expression = new ParameterReplacer(parameter, authorized.Expression).Visit(body)!;
        return source.Provider.CreateQuery<T>(expression);
    }

    public override IReadOnlyList<ProtectedPath> ProtectedPaths() => ProtectedPathExtractor.For(permission, bindings);
}

/// <summary>
/// Immutable, grant-free query recipe. Exposes no IQueryable, IEnumerable, IAsyncEnumerable or enumerator.
/// Every terminal is ONE authorization operation: frame check, fresh snapshot (refresh on expiry), <c>source.Where(P)</c>,
/// spliced shapes, terminal operator, then the provider executor, which buffers or reads and DISPOSES the reader before the
/// task completes. Repeated calls re-authorize. Results are materialized data.
/// </summary>
public sealed class AuthorizedQuery<T>
{
    private static readonly MethodInfo CountMethod = QueryableMethod(nameof(Queryable.Count), 1);
    private static readonly MethodInfo LongCountMethod = QueryableMethod(nameof(Queryable.LongCount), 1);
    private static readonly MethodInfo AnyMethod = QueryableMethod(nameof(Queryable.Any), 1);

    private readonly PermissionAccess _access;
    private readonly RecipeRoot _root;
    private readonly IAuthorizedQueryExecutor _executor;
    private readonly ParameterExpression _parameter;
    private readonly Expression _body;
    private readonly bool _mutationSafe;

    internal AuthorizedQuery(
        PermissionAccess access, RecipeRoot root, IAuthorizedQueryExecutor executor,
        ParameterExpression parameter, Expression body, bool mutationSafe)
    {
        _access = access;
        _root = root;
        _executor = executor;
        _parameter = parameter;
        _body = body;
        _mutationSafe = mutationSafe;
    }

    internal static AuthorizedQuery<T> Create(
        PermissionAccess access, IQueryable<T> source, IAuthorizedQueryExecutor executor, ResourceBindings<T>? bindings)
    {
        var parameter = Expression.Parameter(typeof(IQueryable<T>), "q");
        return new AuthorizedQuery<T>(access, new RecipeRoot<T>(source, access.Permission, bindings), executor, parameter, parameter, true);
    }

    /// <summary>
    /// Quoted shaping step, applied AFTER <c>Where(P)</c>. Never invoked: its parameter is replaced by the authorized
    /// expression at execution. Validated here, before any snapshot or I/O. Violations throw
    /// <see cref="AuthorizationConfigurationException"/>.
    /// </summary>
    public AuthorizedQuery<TOut> Then<TOut>(Expression<Func<IQueryable<T>, IQueryable<TOut>>> shape)
    {
        Check.Null(shape);
        var step = ShapeValidator.Validate(shape, _executor);
        var body = new ParameterReplacer(shape.Parameters[0], _body).Visit(shape.Body)!;
        return new AuthorizedQuery<TOut>(_access, _root, _executor, _parameter, body, _mutationSafe && step);
    }

    public Task<Either<Exception, IReadOnlyList<T>>> ToListAsync(CancellationToken cancellationToken)
        => RunAsync<IReadOnlyList<T>>(async q => await _executor.ToListAsync(q, cancellationToken).ConfigureAwait(false), cancellationToken);

    /// <summary>The first row, or <c>None</c> for no row (<c>Either</c> cannot carry a null result).</summary>
    public Task<Either<Exception, Option<T>>> FirstOrDefaultAsync(CancellationToken cancellationToken)
        => RunAsync(async q => Single(await _executor.ToListAsync(q.Take(1), cancellationToken).ConfigureAwait(false)), cancellationToken);

    /// <summary>The only row, or <c>None</c> for no row. More than one row gives <c>Left(InvalidOperationException)</c>.</summary>
    public Task<Either<Exception, Option<T>>> SingleOrDefaultAsync(CancellationToken cancellationToken)
        => RunAsync(async q =>
        {
            var rows = await _executor.ToListAsync(q.Take(2), cancellationToken).ConfigureAwait(false);
            return rows.Count > 1 ? throw new InvalidOperationException("Sequence contains more than one element.") : Single(rows);
        }, cancellationToken);

    private static Option<T> Single(List<T> rows) => rows.Count == 0 ? Option<T>.None : Option<T>.Some(rows[0]);

    public Task<Either<Exception, int>> CountAsync(CancellationToken cancellationToken)
        => RunAsync(q => Scalar<int>(q, Expression.Call(CountMethod.MakeGenericMethod(typeof(T)), q.Expression), cancellationToken), cancellationToken);

    public Task<Either<Exception, long>> LongCountAsync(CancellationToken cancellationToken)
        => RunAsync(q => Scalar<long>(q, Expression.Call(LongCountMethod.MakeGenericMethod(typeof(T)), q.Expression), cancellationToken), cancellationToken);

    public Task<Either<Exception, bool>> AnyAsync(CancellationToken cancellationToken)
        => RunAsync(q => Scalar<bool>(q, Expression.Call(AnyMethod.MakeGenericMethod(typeof(T)), q.Expression), cancellationToken), cancellationToken);

    /// <summary>Element selectors are validated like shapes: they must not reference a query.</summary>
    public Task<Either<Exception, TValue>> SumAsync<TValue>(Expression<Func<T, TValue>> selector, CancellationToken cancellationToken)
        where TValue : struct, INumber<TValue>
    {
        Check.Null(selector);
        ShapeValidator.ValidateSelector(selector);
        var method = SelectorMethod(nameof(Queryable.Sum), typeof(TValue));
        return RunAsync(q => Scalar<TValue>(q, Expression.Call(method, q.Expression, Expression.Quote(selector)), cancellationToken), cancellationToken);
    }

    public Task<Either<Exception, TValue?>> MinAsync<TValue>(Expression<Func<T, TValue>> selector, CancellationToken cancellationToken)
    {
        Check.Null(selector);
        ShapeValidator.ValidateSelector(selector);
        var method = GenericSelectorMethod(nameof(Queryable.Min), typeof(TValue));
        return RunAsync<TValue?>(q => Scalar<TValue?>(q, Expression.Call(method, q.Expression, Expression.Quote(selector)), cancellationToken), cancellationToken);
    }

    public Task<Either<Exception, TValue?>> MaxAsync<TValue>(Expression<Func<T, TValue>> selector, CancellationToken cancellationToken)
    {
        Check.Null(selector);
        ShapeValidator.ValidateSelector(selector);
        var method = GenericSelectorMethod(nameof(Queryable.Max), typeof(TValue));
        return RunAsync<TValue?>(q => Scalar<TValue?>(q, Expression.Call(method, q.Expression, Expression.Quote(selector)), cancellationToken), cancellationToken);
    }

    /// <summary>Average of the selected values; <c>None</c> for no rows.</summary>
    public Task<Either<Exception, Option<double>>> AverageAsync<TValue>(Expression<Func<T, TValue>> selector, CancellationToken cancellationToken)
        where TValue : struct, INumber<TValue>
    {
        Check.Null(selector);
        ShapeValidator.ValidateSelector(selector);

        var nullable = typeof(Nullable<>).MakeGenericType(typeof(TValue));
        var method = SelectorMethod(nameof(Queryable.Average), nullable);
        var lifted = Expression.Lambda(Expression.Convert(selector.Body, nullable), selector.Parameters);
        return RunAsync(q => AverageScalar<TValue>(q, Expression.Call(method, q.Expression, Expression.Quote(lifted)), cancellationToken), cancellationToken);
    }

    /// <summary>Bulk delete: single-statement, mutation-safe (Where-only) recipes on a bulk executor only.</summary>
    public Task<Either<Exception, int>> ExecuteDeleteAsync(CancellationToken cancellationToken)
    {
        RequireBulk("ExecuteDeleteAsync");
        return RunAsync(q => _executor.ExecuteDeleteAsync(q, cancellationToken), cancellationToken);
    }

    /// <summary>
    /// Bulk update under the bulk-setter policy: the executor must PROVE that no setter target can change a path read by a
    /// binding or kind-2 condition. <c>Overlap</c> and <c>Unprovable</c> throw before the frame check and any I/O.
    /// </summary>
    public Task<Either<Exception, int>> ExecuteUpdateAsync(Action<AuthorizedUpdateSetters<T>> setters, CancellationToken cancellationToken)
    {
        Check.Null(setters);
        RequireBulk("ExecuteUpdateAsync");

        var builder = new AuthorizedUpdateSetters<T>();
        setters(builder);
        var plan = builder.Build();

        var paths = _root.ProtectedPaths();
        var source = _root.Source as IQueryable<T>
            ?? throw new AuthorizationConfigurationException("ExecuteUpdateAsync needs a recipe over its root entity type.");

        UpdateDisjointness proof;
        try
        {
            proof = _executor.ProveUpdateDisjoint(source, paths, plan)
                ?? new UpdateDisjointness.Unprovable("the executor returned no result");
        }
        catch (Exception ex)
        {
            proof = new UpdateDisjointness.Unprovable($"the proof failed: {ex.Message}");
        }

        if (proof is UpdateDisjointness.Proven && paths.Any(p => p.IsUnanalyzable))
            proof = new UpdateDisjointness.Unprovable("a binding or condition of the permission is unanalyzable");

        if (proof is not UpdateDisjointness.Proven)
            throw Rejection(proof, paths, plan);

        return RunAsync(q => _executor.ExecuteUpdateAsync(q, plan, cancellationToken), cancellationToken);
    }

    private async Task<Either<Exception, TResult>> RunAsync<TResult>(Func<IQueryable<T>, Task<TResult>> run, CancellationToken cancellationToken)
    {
        // Frame check and a fresh snapshot (refreshing an expired one); this also records usage for the guard.
        var resolved = await _access.SnapshotAsync(cancellationToken).ConfigureAwait(false);
        if (resolved.TryGetLeft(out var failure, out var snapshot))
            return failure;

        try
        {
            var query = _root.Build<T>(snapshot, _parameter, _body);
            return await run(query).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            return ex;
        }
    }

    private Task<TScalar> Scalar<TScalar>(IQueryable<T> query, Expression scalar, CancellationToken cancellationToken)
        => _executor.ExecuteScalarAsync<TScalar>(query.Provider, scalar, cancellationToken);

    private async Task<Option<double>> AverageScalar<TValue>(IQueryable<T> query, Expression scalar, CancellationToken cancellationToken)
    {
        double? average;
        if (typeof(TValue) == typeof(float))
            average = await Scalar<float?>(query, scalar, cancellationToken).ConfigureAwait(false);
        else if (typeof(TValue) == typeof(decimal))
            average = (double?)await Scalar<decimal?>(query, scalar, cancellationToken).ConfigureAwait(false);
        else
            average = await Scalar<double?>(query, scalar, cancellationToken).ConfigureAwait(false);
        return average is { } value ? Option<double>.Some(value) : Option<double>.None;
    }

    private void RequireBulk(string operation)
    {
        if (!_mutationSafe)
            throw new AuthorizationConfigurationException(
                $"{operation} runs only on recipes made of Where steps; a shape with Select, Skip/Take, ordering, Distinct, GroupBy or SelectMany does not target the original rows.");
        if (!_executor.SupportsBulk)
            throw new AuthorizationConfigurationException(
                $"{operation} is not supported by the executor '{_executor.GetType().Name}'.");
    }

    private AuthorizationConfigurationException Rejection(UpdateDisjointness proof, IReadOnlyList<ProtectedPath> paths, AuthorizedUpdatePlan<T> plan)
    {
        const string Alternative =
            "Scope-changing updates use the checked per-resource path: load with Query(...).SingleOrDefaultAsync, EnsureAsync on the destination, mutate the entity and save in the handler transaction.";

        var detail = proof switch
        {
            UpdateDisjointness.Overlap o =>
                $"the update target '{o.Target}' overlaps the protected path '{o.Protected}' ({o.Protected.Origin}) in column '{o.Column}'",
            UpdateDisjointness.Unprovable u =>
                $"it could not be proven that the update targets ({string.Join(", ", plan.Assignments.Select(a => $"'{a.Target}'"))}) leave the {paths.Count} protected path(s) of '{_access.Permission.Id}' unchanged: {u.Reason}"
                + (paths.FirstOrDefault(p => p.IsUnanalyzable) is { } bad ? $" (unanalyzable: {bad.Origin})" : string.Empty),
            _ => "the disjointness proof returned an unknown result"
        };

        return new AuthorizationConfigurationException($"Bulk update rejected for '{typeof(T).Name}': {detail}. {Alternative}");
    }

    private static MethodInfo QueryableMethod(string name, int parameters)
        => typeof(Queryable).GetMethods().Single(m => m.Name == name && m.GetParameters().Length == parameters && m.IsGenericMethodDefinition);

    /// <summary>Non-generic-result overload (Sum, Average): the selector returns exactly <paramref name="valueType"/>.</summary>
    private static MethodInfo SelectorMethod(string name, Type valueType)
    {
        foreach (var candidate in typeof(Queryable).GetMethods())
        {
            if (candidate.Name != name || candidate.GetGenericArguments().Length != 1 || candidate.GetParameters().Length != 2)
                continue;

            var selector = candidate.GetParameters()[1].ParameterType;
            if (!selector.IsGenericType || selector.GetGenericTypeDefinition() != typeof(Expression<>))
                continue;

            var func = selector.GetGenericArguments()[0];
            if (func.GetGenericArguments()[1] == valueType)
                return candidate.MakeGenericMethod(typeof(T));
        }

        throw new AuthorizationConfigurationException($"'{name}' does not support values of type '{valueType.Name}'.");
    }

    /// <summary>Min and Max: <c>Min&lt;TSource, TResult&gt;(source, selector)</c>.</summary>
    private static MethodInfo GenericSelectorMethod(string name, Type valueType)
    {
        var method = typeof(Queryable).GetMethods().Single(m =>
            m.Name == name && m.GetGenericArguments().Length == 2 && m.GetParameters().Length == 2
            && m.GetParameters()[1].ParameterType.IsGenericType
            && m.GetParameters()[1].ParameterType.GetGenericTypeDefinition() == typeof(Expression<>));
        return method.MakeGenericMethod(typeof(T), valueType);
    }
}
