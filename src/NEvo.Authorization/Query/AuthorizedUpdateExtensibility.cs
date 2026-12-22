using System.Collections.ObjectModel;
using System.Linq.Expressions;

using NEvo.Authorization;

namespace NEvo.Authorization.Extensibility;

/// <summary>Immutable, validated plan handed to executors. Created only by NEvo.Authorization.</summary>
public sealed class AuthorizedUpdatePlan<T>
{
    internal AuthorizedUpdatePlan(IReadOnlyList<AuthorizedAssignment<T>> assignments)
        => Assignments = new ReadOnlyCollection<AuthorizedAssignment<T>>(assignments.ToArray());

    public IReadOnlyList<AuthorizedAssignment<T>> Assignments { get; }
}

public enum AuthorizedAssignmentKind
{
    Constant,
    Computed
}

/// <summary>One assignment of a plan. Sealed generic subclasses are internal; executors cannot create or alter one.</summary>
public abstract class AuthorizedAssignment<T>
{
    private protected AuthorizedAssignment(LambdaExpression target, Type propertyType, AuthorizedAssignmentKind kind)
    {
        Target = target;
        PropertyType = propertyType;
        Kind = kind;
    }

    /// <summary>For example <c>x =&gt; x.Status</c> or <c>x =&gt; EF.Property&lt;Guid&gt;(x, "CompanyKey")</c>; opaque to the core.</summary>
    public LambdaExpression Target { get; }

    public Type PropertyType { get; }

    public AuthorizedAssignmentKind Kind { get; }

    /// <summary>Set when <see cref="Kind"/> is <see cref="AuthorizedAssignmentKind.Constant"/>.</summary>
    public virtual object? ConstantValue => null;

    /// <summary>Set when <see cref="Kind"/> is <see cref="AuthorizedAssignmentKind.Computed"/>.</summary>
    public virtual LambdaExpression? ValueExpression => null;

    /// <summary>Typed, reflection-free translation.</summary>
    public abstract TResult Accept<TResult>(IAuthorizedAssignmentVisitor<T, TResult> visitor);
}

public interface IAuthorizedAssignmentVisitor<T, out TResult>
{
    TResult VisitConstant<TProperty>(Expression<Func<T, TProperty>> target, TProperty value);

    TResult VisitComputed<TProperty>(Expression<Func<T, TProperty>> target, Expression<Func<T, TProperty>> value);
}
