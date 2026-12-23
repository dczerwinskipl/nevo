using Microsoft.EntityFrameworkCore;

using System.Linq.Expressions;

namespace NEvo.Authorization.EntityFramework;

/// <summary>
/// EF pass-through shaping on recipes. Each call is a validated <c>Then</c> step: the executor's pass-through operators do
/// not change row membership, so the authorization <c>WHERE</c> stays first and the mutation-safe flag is unaffected by
/// <c>AsNoTracking</c>.
/// </summary>
public static class AuthorizedQueryEntityFrameworkExtensions
{
    public static AuthorizedQuery<T> AsNoTracking<T>(this AuthorizedQuery<T> query) where T : class
    {
        ArgumentNullException.ThrowIfNull(query);
        return query.Then(q => q.AsNoTracking());
    }

    public static AuthorizedQuery<T> Include<T, TProperty>(this AuthorizedQuery<T> query, Expression<Func<T, TProperty>> navigation) where T : class
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(navigation);

        var parameter = Expression.Parameter(typeof(IQueryable<T>), "q");
        var include = typeof(EntityFrameworkQueryableExtensions).GetMethods()
            .Single(m => m.Name == nameof(EntityFrameworkQueryableExtensions.Include) && m.GetGenericArguments().Length == 2
                         && m.GetParameters()[1].ParameterType.IsGenericType
                         && m.GetParameters()[1].ParameterType.GetGenericTypeDefinition() == typeof(Expression<>))
            .MakeGenericMethod(typeof(T), typeof(TProperty));
        var shape = Expression.Lambda<Func<IQueryable<T>, IQueryable<T>>>(
            Expression.Call(include, parameter, Expression.Quote(navigation)), parameter);
        return query.Then(shape);
    }
}
