using NEvo.Authorization.Extensibility;
using System.Linq.Expressions;
using System.Reflection;

namespace NEvo.Authorization;

/// <summary>
/// Validates a shaping step before any snapshot or I/O (architecture §3b rules 1–5). The check does not depend on grants.
/// The guarantee: every output element derives from an authorized row, a group of authorized rows or a navigation of one.
/// </summary>
internal static class ShapeValidator
{
    private static readonly System.Collections.Generic.HashSet<string> Allowed = new(StringComparer.Ordinal)
    {
        // Narrowing
        nameof(Queryable.Where), nameof(Queryable.SkipWhile), nameof(Queryable.TakeWhile), nameof(Queryable.Skip), nameof(Queryable.Take),
        nameof(Queryable.SkipLast), nameof(Queryable.TakeLast), nameof(Queryable.Distinct), nameof(Queryable.DistinctBy), nameof(Queryable.OfType),
        // Ordering
        nameof(Queryable.OrderBy), nameof(Queryable.OrderByDescending), nameof(Queryable.ThenBy), nameof(Queryable.ThenByDescending),
        nameof(Queryable.Reverse), nameof(Queryable.Order), nameof(Queryable.OrderDescending),
        // Per-row projection, grouping, navigation expansion
        nameof(Queryable.Select), nameof(Queryable.Cast), nameof(Queryable.GroupBy), nameof(Queryable.SelectMany)
    };

    private static readonly System.Collections.Generic.HashSet<string> PredicateOperators = new(StringComparer.Ordinal)
    {
        nameof(Queryable.Where), nameof(Queryable.SkipWhile), nameof(Queryable.TakeWhile)
    };

    private static readonly System.Collections.Generic.HashSet<string> Rejected = new(StringComparer.Ordinal)
    {
        nameof(Queryable.Concat), nameof(Queryable.Union), nameof(Queryable.UnionBy), nameof(Queryable.Intersect), nameof(Queryable.IntersectBy),
        nameof(Queryable.Except), nameof(Queryable.ExceptBy), nameof(Queryable.Join), nameof(Queryable.GroupJoin), "LeftJoin", "RightJoin",
        nameof(Queryable.Zip), nameof(Queryable.Append), nameof(Queryable.Prepend), nameof(Queryable.DefaultIfEmpty), nameof(Queryable.AsQueryable),
        "IgnoreQueryFilters", "FromSql", "FromSqlRaw", "FromSqlInterpolated"
    };

    private static readonly System.Collections.Generic.HashSet<string> MutationSafePassThrough = new(StringComparer.Ordinal) { "TagWith", "AsTracking" };

    /// <summary>Validates <paramref name="shape"/> and returns whether it only narrows with <c>Where</c> (mutation-safe).</summary>
    public static bool Validate(LambdaExpression shape, IAuthorizedQueryExecutor executor)
    {
        var parameter = shape.Parameters[0];

        var count = ParameterCounter.Count(shape.Body, parameter);
        if (count != 1)
            throw Fail($"the shape parameter must be used exactly once, as the innermost source of a call chain (used {count} times)");

        var current = StripConversions(shape.Body);
        var mutationSafe = true;
        while (current is MethodCallExpression call)
        {
            var method = call.Method;
            if (!method.IsStatic || call.Arguments.Count == 0)
                throw Fail($"'{method.Name}' is not a supported shaping operator");

            mutationSafe &= ValidateStep(call, method, executor);
            current = StripConversions(call.Arguments[0]);
        }

        if (current != parameter)
            throw Fail("the shape must be a chain of method calls whose innermost source is the shape parameter");

        return mutationSafe;
    }

    /// <summary>Validates a terminal element selector like a non-predicate lambda.</summary>
    public static void ValidateSelector(LambdaExpression selector)
        => QueryRootScanner.RejectRoots(selector, $"The selector '{selector}'");

    private static bool ValidateStep(MethodCallExpression call, MethodInfo method, IAuthorizedQueryExecutor executor)
    {
        var isQueryable = method.DeclaringType == typeof(Queryable);
        var passThrough = IsPassThrough(method, executor);

        if (!passThrough)
        {
            if (Rejected.Contains(method.Name))
                throw Fail($"'{method.Name}' adds or substitutes rows or needs a second query root; combine authorized sets in memory instead");
            if (!isQueryable || !Allowed.Contains(method.Name))
                throw Fail($"'{method.DeclaringType?.Name}.{method.Name}' is not an allowed shaping operator");
        }

        var predicateOperator = isQueryable && !passThrough && PredicateOperators.Contains(method.Name);
        var indexed = false;

        for (var i = 1; i < call.Arguments.Count; i++)
        {
            var argument = call.Arguments[i];
            if (Unquote(argument) is LambdaExpression lambda)
            {
                indexed |= lambda.Parameters.Count > 1 && isQueryable && method.Name is "Select" or "Where" or "SkipWhile" or "TakeWhile";
                if (isQueryable && !passThrough)
                    ValidateLambda(method.Name, i, lambda);

                if (!predicateOperator && QueryRootScanner.FindRoot(lambda) is { } root)
                    throw Fail($"a lambda of '{method.Name}' references an additional query source ({root}); roots are admitted only inside Where, SkipWhile and TakeWhile predicates");
            }
            else if (QueryRootScanner.FindRoot(argument) is { } root)
            {
                throw Fail($"an argument of '{method.Name}' references an additional query source ({root})");
            }
        }

        if (isQueryable && !passThrough && method.Name == nameof(Queryable.GroupBy)
            && method.GetParameters().Any(p => p.ParameterType.IsGenericType && p.ParameterType.GetGenericTypeDefinition() == typeof(IEqualityComparer<>)))
            throw Fail("'GroupBy' with an equality comparer is not allowed");

        if (passThrough)
            return MutationSafePassThrough.Contains(method.Name);

        return method.Name == nameof(Queryable.Where) && !indexed;
    }

    private static void ValidateLambda(string operatorName, int argumentIndex, LambdaExpression lambda)
    {
        switch (operatorName)
        {
            case nameof(Queryable.Select) when lambda.Parameters.Count != 1:
                throw Fail("an indexed 'Select' is not allowed");
            case nameof(Queryable.SelectMany) when argumentIndex == 1:
                if (lambda.Parameters.Count != 1)
                    throw Fail("an indexed 'SelectMany' is not allowed");
                if (!IsNavigationOf(lambda.Body, lambda.Parameters[0]))
                    throw Fail("the collection selector of 'SelectMany' must be a navigation of its own parameter (for example x => x.Lines)");
                break;
        }
    }

    private static bool IsNavigationOf(Expression body, ParameterExpression parameter)
    {
        var current = StripConversions(body);
        if (current is not MemberExpression)
            return false;

        while (current is MemberExpression member)
            current = member.Expression is null ? null : StripConversions(member.Expression);
        return current == parameter;
    }

    private static bool IsPassThrough(MethodInfo method, IAuthorizedQueryExecutor executor)
        => executor.PassThroughShapeOperators.Contains(method)
           || (method.IsGenericMethod && executor.PassThroughShapeOperators.Contains(method.GetGenericMethodDefinition()));

    private static Expression StripConversions(Expression expression)
    {
        while (expression is UnaryExpression { NodeType: ExpressionType.Convert or ExpressionType.ConvertChecked or ExpressionType.TypeAs } unary
               && !unary.Type.IsValueType && !unary.Operand.Type.IsValueType)
            expression = unary.Operand;
        return expression;
    }

    private static Expression Unquote(Expression expression)
        => expression is UnaryExpression { NodeType: ExpressionType.Quote } quote ? quote.Operand : expression;

    private static AuthorizationConfigurationException Fail(string reason)
        => new($"Invalid authorized query shape: {reason}.");

    private sealed class ParameterCounter(ParameterExpression target) : ExpressionVisitor
    {
        private int _count;

        public static int Count(Expression body, ParameterExpression parameter)
        {
            var counter = new ParameterCounter(parameter);
            counter.Visit(body);
            return counter._count;
        }

        protected override Expression VisitParameter(ParameterExpression node)
        {
            if (node == target)
                _count++;
            return node;
        }
    }
}
