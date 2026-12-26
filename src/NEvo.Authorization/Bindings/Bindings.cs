using NEvo.Core;

using System.Linq.Expressions;

namespace NEvo.Authorization;

public interface IScopeBindingProvider
{
    void Configure(ScopeBindingBuilder bindings);
}

/// <summary>Values are inlined as constants when a condition is composed.</summary>
public sealed record ConditionContext(Principal Actor, Principal Effective);

/// <summary>Kind-3 condition: evaluated by point checks only (<c>EnsureAsync</c>), never expressible as a query.</summary>
public interface IPointCondition<in T>
{
    Task<Either<Exception, bool>> EvaluateAsync(T resource, ConditionContext context, CancellationToken cancellationToken);
}

public sealed class ScopeBindingBuilder
{
    private readonly Dictionary<Type, object> _bindings = [];

    public ResourceBindingBuilder<T> For<T>()
        => new(GetOrAdd<T>());

    internal IReadOnlyDictionary<Type, object> Bindings => _bindings;

    private ResourceBindings<T> GetOrAdd<T>()
    {
        if (!_bindings.TryGetValue(typeof(T), out var existing))
            _bindings[typeof(T)] = existing = new ResourceBindings<T>();
        return (ResourceBindings<T>)existing;
    }
}

public sealed class ResourceBindingBuilder<T>
{
    private readonly ResourceBindings<T> _bindings;

    internal ResourceBindingBuilder(ResourceBindings<T> bindings) => _bindings = bindings;

    /// <summary>Dimension membership: grant values contain <paramref name="selector"/>(resource).</summary>
    public ResourceBindingBuilder<T> Dimension<TValue>(ScopeDimension<TValue> dimension, Expression<Func<T, TValue>> selector)
        where TValue : IParsable<TValue>
    {
        Check.Null(dimension);
        Check.Null(selector);
        if (!_bindings.Dimensions.TryAdd(dimension.Id, new DimensionBinding<T, TValue>(dimension, selector)))
            throw new AuthorizationConfigurationException($"Dimension '{dimension.Id}' is bound more than once for '{typeof(T).FullName}'.");
        return this;
    }

    /// <summary>Kind-2: expressible condition, ANDed into the grant predicate for that permission.</summary>
    public ResourceBindingBuilder<T> Condition<TPermission>(Expression<Func<T, ConditionContext, bool>> condition)
        where TPermission : IPermissionDefinition
    {
        Check.Null(condition);
        _bindings.AddCondition(TPermission.Descriptor.Id, condition);
        return this;
    }

    /// <summary>Kind-3: point-only; <c>IsAllowedAsync</c> and <c>Query</c> for the permission on <typeparamref name="T"/> throw.</summary>
    public ResourceBindingBuilder<T> PointOnlyCondition<TPermission, TCondition>()
        where TPermission : IPermissionDefinition
        where TCondition : class, IPointCondition<T>
    {
        _bindings.AddPointCondition(TPermission.Descriptor.Id, typeof(TCondition));
        return this;
    }
}

internal abstract class DimensionBinding<T>
{
    public abstract ScopeDimension Dimension { get; }

    /// <summary>The member selector, used to compute protected paths for bulk updates.</summary>
    public abstract LambdaExpression Selector { get; }

    /// <summary>Membership of the selected member in the given wire values (null is never contained).</summary>
    public abstract Expression Contains(ParameterExpression resource, IEnumerable<string> wireValues);
}

internal sealed class DimensionBinding<T, TValue>(ScopeDimension<TValue> dimension, Expression<Func<T, TValue>> selector)
    : DimensionBinding<T>
    where TValue : IParsable<TValue>
{
    private static readonly System.Reflection.MethodInfo ContainsMethod = typeof(Enumerable).GetMethods()
        .Single(m => m.Name == nameof(Enumerable.Contains) && m.GetParameters().Length == 2)
        .MakeGenericMethod(typeof(TValue));

    public override ScopeDimension Dimension => dimension;

    public override LambdaExpression Selector => selector;

    public override Expression Contains(ParameterExpression resource, IEnumerable<string> wireValues)
    {
        var values = wireValues.Select(w => dimension.TryParse(w, out var v) ? v : throw new AuthorizationConfigurationException($"Grant value '{w}' is not valid for dimension '{dimension.Id}'.")).ToArray();
        var member = new ParameterReplacer(selector.Parameters[0], resource).Visit(selector.Body)!;
        return Expression.Call(ContainsMethod, Expression.Constant(values), member);
    }
}

/// <summary>Type-erased view of a resource type's bindings (startup validation of message types).</summary>
internal interface IResourceBindings
{
    IReadOnlyCollection<string> DimensionIds { get; }
}

internal sealed class ResourceBindings<T> : IResourceBindings
{
    public IReadOnlyCollection<string> DimensionIds => Dimensions.Keys;

    public Dictionary<string, DimensionBinding<T>> Dimensions { get; } = new(StringComparer.Ordinal);

    public Dictionary<PermissionId, List<Expression<Func<T, ConditionContext, bool>>>> Conditions { get; } = [];

    public Dictionary<PermissionId, List<Type>> PointConditions { get; } = [];

    public void AddCondition(PermissionId permission, Expression<Func<T, ConditionContext, bool>> condition)
    {
        if (!Conditions.TryGetValue(permission, out var list))
            Conditions[permission] = list = [];
        list.Add(condition);
    }

    public void AddPointCondition(PermissionId permission, Type type)
    {
        if (!PointConditions.TryGetValue(permission, out var list))
            PointConditions[permission] = list = [];
        if (!list.Contains(type))
            list.Add(type);
    }

    public void MergeInto(ResourceBindings<T> target)
    {
        foreach (var (id, binding) in Dimensions)
        {
            if (!target.Dimensions.TryAdd(id, binding))
                throw new AuthorizationConfigurationException($"Dimension '{id}' is bound more than once for '{typeof(T).FullName}'.");
        }

        foreach (var (permission, list) in Conditions)
            foreach (var condition in list)
                target.AddCondition(permission, condition);

        foreach (var (permission, list) in PointConditions)
            foreach (var type in list)
                target.AddPointCondition(permission, type);
    }
}

internal sealed class ParameterReplacer(ParameterExpression from, Expression to) : ExpressionVisitor
{
    protected override Expression VisitParameter(ParameterExpression node) => node == from ? to : base.VisitParameter(node);
}

/// <summary>Grant-independent binding data, built once from all registered <see cref="IScopeBindingProvider"/>s.</summary>
internal sealed class BindingRegistry
{
    private readonly Dictionary<Type, object> _byType = [];

    public BindingRegistry(IEnumerable<IScopeBindingProvider> providers)
    {
        foreach (var provider in providers)
        {
            var builder = new ScopeBindingBuilder();
            provider.Configure(builder);
            foreach (var (type, bindings) in builder.Bindings)
            {
                if (!_byType.TryGetValue(type, out var existing))
                {
                    _byType[type] = bindings;
                    continue;
                }

                // Merge providers that bind the same resource type.
                typeof(BindingRegistry).GetMethod(nameof(Merge), System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!
                    .MakeGenericMethod(type).Invoke(null, [bindings, existing]);
            }
        }
    }

    /// <summary>The bindings registered for exactly <paramref name="resourceType"/>, or null.</summary>
    public IResourceBindings? Find(Type resourceType) => _byType.TryGetValue(resourceType, out var b) ? (IResourceBindings)b : null;

    public ResourceBindings<T>? For<T>() => _byType.TryGetValue(typeof(T), out var b) ? (ResourceBindings<T>)b : null;

    private static void Merge<T>(ResourceBindings<T> source, ResourceBindings<T> target) => source.MergeInto(target);
}
