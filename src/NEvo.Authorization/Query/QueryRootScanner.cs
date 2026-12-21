using System.Linq.Expressions;
using System.Reflection;

namespace NEvo.Authorization;

/// <summary>
/// Finds additional <see cref="IQueryable"/> roots: any query reachable in an expression other than through a lambda
/// parameter (a captured DbSet, <c>db.Set&lt;X&gt;()</c>, another query, <c>AsQueryable</c> over a captured value).
/// </summary>
internal static class QueryRootScanner
{
    /// <summary>Returns a description of the first additional root, or <c>null</c>.</summary>
    public static string? FindRoot(Expression expression)
    {
        var finder = new RootFinder();
        finder.Visit(expression);
        return finder.Found;
    }

    public static void RejectRoots(LambdaExpression lambda, string what)
    {
        if (FindRoot(lambda) is { } root)
            throw new AuthorizationConfigurationException(
                $"{what} references an additional query source ({root}). Additional roots are admitted only inside Where, SkipWhile and TakeWhile predicates.");
    }

    public static bool IsParameterRooted(Expression? expression)
    {
        while (true)
        {
            switch (expression)
            {
                case null:
                    return false;
                case ParameterExpression:
                    return true;
                case UnaryExpression { NodeType: ExpressionType.Convert or ExpressionType.ConvertChecked or ExpressionType.TypeAs } u:
                    expression = u.Operand;
                    break;
                case MemberExpression m:
                    expression = m.Expression;
                    break;
                case MethodCallExpression c:
                    expression = c.Object ?? (c.Arguments.Count > 0 ? c.Arguments[0] : null);
                    break;
                default:
                    return false;
            }
        }
    }

    private sealed class RootFinder : ExpressionVisitor
    {
        public string? Found { get; private set; }

        public override Expression? Visit(Expression? node)
        {
            if (node is null || Found is not null)
                return node;

            if (node is not LambdaExpression && typeof(IQueryable).IsAssignableFrom(node.Type) && !IsParameterRooted(node))
            {
                Found = Describe(node);
                return node;
            }

            if (node is ConstantExpression { Value: IQueryable constant })
            {
                Found = $"a captured {constant.GetType().Name}";
                return node;
            }

            if (node is MemberExpression member && !IsParameterRooted(member) && TryEvaluateCaptured(member, out var value) && value is IQueryable query)
            {
                Found = $"a captured {query.GetType().Name} in '{member}'";
                return node;
            }

            return base.Visit(node);
        }

        private static string Describe(Expression node) => $"'{node}' of type {node.Type.Name}";

        private static bool TryEvaluateCaptured(MemberExpression member, out object? value)
        {
            value = null;
            try
            {
                object? target;
                switch (member.Expression)
                {
                    case ConstantExpression constant:
                        target = constant.Value;
                        break;
                    case MemberExpression inner when TryEvaluateCaptured(inner, out var innerValue):
                        target = innerValue;
                        break;
                    case null:
                        target = null;
                        break;
                    default:
                        return false;
                }

                value = member.Member switch
                {
                    FieldInfo field => field.GetValue(target),
                    PropertyInfo { GetMethod.IsStatic: true } property => property.GetValue(null),
                    PropertyInfo property when target is not null => property.GetValue(target),
                    _ => null
                };
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }
    }
}
