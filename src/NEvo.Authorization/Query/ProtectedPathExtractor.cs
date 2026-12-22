using NEvo.Authorization.Extensibility;
using System.Linq.Expressions;

namespace NEvo.Authorization;

/// <summary>
/// Computes the <see cref="ProtectedPath"/>s of (permission, T) without a model (architecture §3b, bulk-setter policy 1):
/// every dimension binding selector of T for the permission's dimensions and every kind-2 condition. A binding or
/// condition that cannot be analyzed becomes a single <c>Unanalyzable</c> path, so no update can be proven safe.
/// </summary>
internal static class ProtectedPathExtractor
{
    public static IReadOnlyList<ProtectedPath> For<T>(PermissionDescriptor permission, ResourceBindings<T>? bindings)
    {
        var result = new List<ProtectedPath>();
        if (bindings is null)
            return result;

        foreach (var dimension in permission.Dimensions)
        {
            if (bindings.Dimensions.TryGetValue(dimension.Id, out var binding))
                result.AddRange(Analyze(binding.Selector, $"binding {dimension.Id} of {typeof(T).Name}"));
        }

        if (bindings.Conditions.TryGetValue(permission.Id, out var conditions))
        {
            for (var i = 0; i < conditions.Count; i++)
                result.AddRange(Analyze(conditions[i], $"condition #{i + 1} of ({permission.Id}, {typeof(T).Name})"));
        }

        return result;
    }

    public static IReadOnlyList<ProtectedPath> Analyze(LambdaExpression lambda, string origin)
    {
        if (QueryRootScanner.FindRoot(lambda.Body) is { } root)
            return [ProtectedPath.Unanalyzable($"it contains an additional query root ({root})", origin)];

        var walker = new Walker(lambda.Parameters[0], origin);
        walker.Visit(lambda.Body);

        if (walker.Reason is { } reason)
            return [ProtectedPath.Unanalyzable(reason, origin)];

        return walker.Paths;
    }

    private sealed class Walker : ExpressionVisitor
    {
        private static readonly System.Collections.Generic.HashSet<string> ElementPreserving = new(StringComparer.Ordinal)
        {
            "Where", "OrderBy", "OrderByDescending", "ThenBy", "ThenByDescending", "Distinct", "Take", "Skip", "TakeWhile", "SkipWhile",
            "Reverse", "AsEnumerable", "AsQueryable", "ToList", "ToArray"
        };

        private readonly Dictionary<ParameterExpression, IReadOnlyList<LambdaExpression>> _bound = [];
        private readonly string _origin;
        private readonly System.Collections.Generic.HashSet<string> _keys = [];

        public Walker(ParameterExpression resource, string origin)
        {
            _bound[resource] = [];
            _origin = origin;
        }

        public string? Reason { get; private set; }

        public List<ProtectedPath> Paths { get; } = [];

        public override Expression? Visit(Expression? node)
            => Reason is null ? base.Visit(node) : node;

        protected override Expression VisitParameter(ParameterExpression node)
        {
            if (_bound.ContainsKey(node))
                Reason ??= "the parameter is used other than as the start of a member chain (passed to a method, compared as a whole or cast)";
            return node;
        }

        protected override Expression VisitMember(MemberExpression node)
        {
            if (TryChain(node, out var root, out var cast))
            {
                if (_bound.ContainsKey(root))
                {
                    if (cast)
                        Reason ??= "the parameter is cast before a member is read";
                    else
                        Emit(_bound[root], node, root);
                }

                return node;
            }

            if (node.Expression is not null && References(node.Expression))
                Reason ??= $"a member is read from the computed expression '{node.Expression}'";
            return node;
        }

        protected override Expression VisitMethodCall(MethodCallExpression node)
        {
            var source = node.Object ?? (node.Arguments.Count > 0 ? node.Arguments[0] : null);
            var lambdas = node.Arguments.Where(a => Unquote(a) is LambdaExpression).ToList();
            if (source is null || lambdas.Count == 0)
                return base.VisitMethodCall(node);

            var binding = Resolve(source);
            if (binding is null)
            {
                if (lambdas.Any(a => ((LambdaExpression)Unquote(a)).Parameters.Count > 0))
                {
                    Reason ??= "a nested lambda's parameter is not bound to a member chain of the resource";
                    return node;
                }

                return base.VisitMethodCall(node);
            }

            var before = Paths.Count;
            foreach (var argument in node.Arguments)
            {
                if (ReferenceEquals(argument, source))
                    continue;

                if (Unquote(argument) is LambdaExpression lambda)
                {
                    if (lambda.Parameters.Count > 0)
                        _bound[lambda.Parameters[0]] = binding;
                    Visit(lambda.Body);
                }
                else
                {
                    Visit(argument);
                }
            }

            if (Paths.Count == before && Reason is null)
                Add(binding);
            return node;
        }

        /// <summary>The path of a collection source: a member chain of a bound parameter, optionally narrowed by element-preserving operators.</summary>
        private IReadOnlyList<LambdaExpression>? Resolve(Expression source)
        {
            if (TryChain(source, out var root, out var cast) && _bound.TryGetValue(root, out var prefix))
            {
                if (cast)
                {
                    Reason ??= "the parameter is cast before a member is read";
                    return null;
                }

                return [.. prefix, Expression.Lambda(source, root)];
            }

            if (Unwrap(source) is MethodCallExpression { Method.IsStatic: true } call
                && call.Arguments.Count > 0 && ElementPreserving.Contains(call.Method.Name))
            {
                var inner = Resolve(call.Arguments[0]);
                if (inner is null)
                    return null;

                foreach (var argument in call.Arguments.Skip(1))
                {
                    if (Unquote(argument) is LambdaExpression lambda)
                    {
                        if (lambda.Parameters.Count > 0)
                            _bound[lambda.Parameters[0]] = inner;
                        Visit(lambda.Body);
                    }
                    else
                    {
                        Visit(argument);
                    }
                }

                return inner;
            }

            return null;
        }

        private void Emit(IReadOnlyList<LambdaExpression> prefix, Expression chain, ParameterExpression root)
            => Add([.. prefix, Expression.Lambda(chain, root)]);

        private void Add(IReadOnlyList<LambdaExpression> segments)
        {
            var key = string.Join(" | ", segments.Select(ExpressionKey.Of));
            if (_keys.Add(key))
                Paths.Add(ProtectedPath.Of(segments, _origin));
        }

        private bool References(Expression expression)
        {
            var finder = new BoundFinder(_bound.Keys);
            finder.Visit(expression);
            return finder.Found;
        }

        /// <summary>A chain of member accesses (through reference casts) that ends at a parameter.</summary>
        private static bool TryChain(Expression expression, out ParameterExpression root, out bool castOfParameter)
        {
            castOfParameter = false;
            root = null!;
            var current = expression;
            while (true)
            {
                switch (current)
                {
                    case MemberExpression { Expression: not null } member:
                        current = member.Expression;
                        break;
                    case UnaryExpression { NodeType: ExpressionType.Convert or ExpressionType.ConvertChecked or ExpressionType.TypeAs } unary:
                        if (unary.Operand is ParameterExpression)
                            castOfParameter = true;
                        current = unary.Operand;
                        break;
                    case ParameterExpression parameter:
                        root = parameter;
                        return !ReferenceEquals(current, expression);
                    default:
                        return false;
                }
            }
        }

        private static Expression Unwrap(Expression expression)
        {
            while (expression is UnaryExpression { NodeType: ExpressionType.Convert or ExpressionType.ConvertChecked or ExpressionType.TypeAs } unary)
                expression = unary.Operand;
            return expression;
        }

        private static Expression Unquote(Expression expression)
            => expression is UnaryExpression { NodeType: ExpressionType.Quote } quote ? quote.Operand : expression;
    }

    private sealed class BoundFinder(IEnumerable<ParameterExpression> bound) : ExpressionVisitor
    {
        private readonly System.Collections.Generic.HashSet<ParameterExpression> _bound = [.. bound];

        public bool Found { get; private set; }

        protected override Expression VisitParameter(ParameterExpression node)
        {
            if (_bound.Contains(node))
                Found = true;
            return node;
        }
    }
}
