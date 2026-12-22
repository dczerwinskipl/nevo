using NEvo.Authorization.Extensibility;
using System.Collections.Concurrent;
using System.Linq.Expressions;
using System.Runtime.CompilerServices;

namespace NEvo.Authorization;

internal sealed record ComposedPredicate<T>(Expression<Func<T, bool>> Expression, Func<T, bool> Compiled);

/// <summary>
/// One predicate per (permission, T) with constants inlined (architecture §5). The composed expression and its
/// compiled delegate are cached on the snapshot instance; binding and condition templates are grant independent.
/// </summary>
internal static class PredicateComposer
{
    private static readonly ConditionalWeakTable<AccessSnapshot, ConcurrentDictionary<(PermissionId, Type), object>> Derived = new();

    public static IReadOnlyList<Grant> ApplicableGrants(AccessSnapshot snapshot, PermissionDescriptor permission)
        => snapshot.Grants.Where(g => g.Permission == permission.Id && IsApplicable(g, permission)).ToList();

    /// <summary>Config checks that do not depend on grants. Throws <see cref="AuthorizationConfigurationException"/>.</summary>
    public static void ValidateForPredicate<T>(PermissionDescriptor permission, ResourceBindings<T>? bindings)
    {
        foreach (var dimension in permission.Dimensions)
        {
            if (bindings is null || !bindings.Dimensions.ContainsKey(dimension.Id))
                throw new AuthorizationConfigurationException(
                    $"Permission '{permission.Id}' declares dimension '{dimension.Id}' but no binding exists for '{typeof(T).FullName}'.");
        }
    }

    public static ComposedPredicate<T> For<T>(AccessSnapshot snapshot, PermissionDescriptor permission, ResourceBindings<T>? bindings)
    {
        var cache = Derived.GetOrCreateValue(snapshot);
        return (ComposedPredicate<T>)cache.GetOrAdd((permission.Id, typeof(T)), _ => Compose(snapshot, permission, bindings));
    }

    private static bool IsApplicable(Grant grant, PermissionDescriptor permission)
        => permission.Dimensions.All(d => grant.Constraints.TryGetValue(d.Id, out var c) && c switch
        {
            ScopeConstraint.Values values => values.Items.Count > 0,
            ScopeConstraint.Unrestricted => true,
            _ => false // An unknown kind fails closed: the grant is not applicable.
        });

    private static ComposedPredicate<T> Compose<T>(AccessSnapshot snapshot, PermissionDescriptor permission, ResourceBindings<T>? bindings)
    {
        var x = Expression.Parameter(typeof(T), "x");
        var grants = ApplicableGrants(snapshot, permission);

        Expression body;
        if (grants.Count == 0)
        {
            body = Expression.Constant(false);
        }
        else
        {
            Expression? anyGrant = null;
            foreach (var grant in grants)
            {
                Expression? clause = null;
                foreach (var dimension in permission.Dimensions)
                {
                    if (grant.Constraints[dimension.Id] is ScopeConstraint.Unrestricted)
                        continue; // Unrestricted: true.
                    if (grant.Constraints[dimension.Id] is not ScopeConstraint.Values values)
                        throw new NotSupportedException("Unknown scope constraint kind."); // Unreachable: IsApplicable excluded it.

                    var membership = bindings!.Dimensions[dimension.Id].Contains(x, values.Items);
                    clause = clause is null ? membership : Expression.AndAlso(clause, membership);
                }

                if (clause is null)
                {
                    anyGrant = Expression.Constant(true);
                    break;
                }

                anyGrant = anyGrant is null ? clause : Expression.OrElse(anyGrant, clause);
            }

            body = anyGrant!;

            if (bindings is not null && bindings.Conditions.TryGetValue(permission.Id, out var conditions))
            {
                var context = Expression.Constant(new ConditionContext(snapshot.Identity.Actor, snapshot.Identity.Effective));
                foreach (var condition in conditions)
                {
                    var inlined = new ParameterReplacer(condition.Parameters[1], context)
                        .Visit(new ParameterReplacer(condition.Parameters[0], x).Visit(condition.Body))!;
                    body = Expression.AndAlso(body, inlined);
                }
            }
        }

        var lambda = Expression.Lambda<Func<T, bool>>(body, x);
        return new ComposedPredicate<T>(lambda, lambda.Compile());
    }
}
