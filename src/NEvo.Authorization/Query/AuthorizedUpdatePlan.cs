using NEvo.Core;

using System.Collections.ObjectModel;
using System.Linq.Expressions;

using NEvo.Authorization.Extensibility;

namespace NEvo.Authorization;

/// <summary>User-facing, write-only builder. Its content becomes an immutable <see cref="AuthorizedUpdatePlan{T}"/>.</summary>
public sealed class AuthorizedUpdateSetters<T>
{
    private readonly List<AuthorizedAssignment<T>> _assignments = [];

    internal AuthorizedUpdateSetters()
    {
    }

    public AuthorizedUpdateSetters<T> SetProperty<TProperty>(Expression<Func<T, TProperty>> property, TProperty value)
    {
        Check.Null(property);
        _assignments.Add(new ConstantAssignment<T, TProperty>(property, value));
        return this;
    }

    public AuthorizedUpdateSetters<T> SetProperty<TProperty>(Expression<Func<T, TProperty>> property, Expression<Func<T, TProperty>> value)
    {
        Check.Null(property);
        Check.Null(value);
        _assignments.Add(new ComputedAssignment<T, TProperty>(property, value));
        return this;
    }

    internal AuthorizedUpdatePlan<T> Build()
    {
        if (_assignments.Count == 0)
            throw new AuthorizationConfigurationException("ExecuteUpdateAsync needs at least one SetProperty assignment.");

        var seen = new System.Collections.Generic.HashSet<string>(StringComparer.Ordinal);
        foreach (var assignment in _assignments)
        {
            QueryRootScanner.RejectRoots(assignment.Target, $"update target '{assignment.Target}'");
            if (assignment.ValueExpression is { } value)
                QueryRootScanner.RejectRoots(value, $"update value '{value}'");

            if (!seen.Add(ExpressionKey.Of(assignment.Target)))
                throw new AuthorizationConfigurationException($"The update plan assigns the target '{assignment.Target}' more than once.");
        }

        return new AuthorizedUpdatePlan<T>(_assignments.ToArray());
    }
}

internal sealed class ConstantAssignment<T, TProperty>(Expression<Func<T, TProperty>> target, TProperty value)
    : AuthorizedAssignment<T>(target, typeof(TProperty), AuthorizedAssignmentKind.Constant)
{
    public override object? ConstantValue => value;

    public override TResult Accept<TResult>(IAuthorizedAssignmentVisitor<T, TResult> visitor)
        => visitor.VisitConstant(target, value);
}

internal sealed class ComputedAssignment<T, TProperty>(Expression<Func<T, TProperty>> target, Expression<Func<T, TProperty>> value)
    : AuthorizedAssignment<T>(target, typeof(TProperty), AuthorizedAssignmentKind.Computed)
{
    public override LambdaExpression? ValueExpression => value;

    public override TResult Accept<TResult>(IAuthorizedAssignmentVisitor<T, TResult> visitor)
        => visitor.VisitComputed(target, value);
}

internal static class ExpressionKey
{
    /// <summary>Structural key of a one-parameter lambda that ignores the parameter's name.</summary>
    public static string Of(LambdaExpression lambda)
    {
        var normalized = new ParameterReplacer(lambda.Parameters[0], Expression.Parameter(lambda.Parameters[0].Type, "p")).Visit(lambda.Body)!;
        return normalized.ToString();
    }
}
