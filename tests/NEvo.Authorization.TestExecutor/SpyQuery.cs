using System.Collections;
using System.Linq.Expressions;

namespace NEvo.Authorization.TestExecutor;

/// <summary>
/// A queryable over an in-memory list that counts every call that reaches its provider. It lives in its own assembly and
/// uses only the public NEvo.Authorization API.
/// </summary>
public sealed class SpyQueryable<T> : IOrderedQueryable<T>
{
    public SpyQueryable(IEnumerable<T> rows, SpyQueryProvider? provider = null)
    {
        var inner = rows.AsQueryable();
        Provider = provider ?? new SpyQueryProvider();
        Expression = inner.Expression;
    }

    internal SpyQueryable(Expression expression, SpyQueryProvider provider)
    {
        Expression = expression;
        Provider = provider;
    }

    public Type ElementType => typeof(T);

    public Expression Expression { get; }

    IQueryProvider IQueryable.Provider => Provider;

    public SpyQueryProvider Provider { get; }

    public IEnumerator<T> GetEnumerator()
    {
        Provider.Record("enumerate");
        return Provider.Inner.CreateQuery<T>(Expression).GetEnumerator();
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

public sealed class SpyQueryProvider : IQueryProvider
{
    private readonly List<string> _calls = [];

    public IQueryProvider Inner { get; } = Array.Empty<int>().AsQueryable().Provider;

    public IReadOnlyList<string> Calls
    {
        get
        {
            lock (_calls)
                return _calls.ToArray();
        }
    }

    internal void Record(string call)
    {
        lock (_calls)
            _calls.Add(call);
    }

    public IQueryable CreateQuery(Expression expression)
    {
        Record("create");
        var element = expression.Type.GetGenericArguments()[0];
        return (IQueryable)Activator.CreateInstance(typeof(SpyQueryable<>).MakeGenericType(element), System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance, null, [expression, this], null)!;
    }

    public IQueryable<TElement> CreateQuery<TElement>(Expression expression)
    {
        Record("create");
        return new SpyQueryable<TElement>(expression, this);
    }

    public object? Execute(Expression expression)
    {
        Record("execute");
        return Inner.Execute(expression);
    }

    public TResult Execute<TResult>(Expression expression)
    {
        Record("execute");
        return Inner.Execute<TResult>(expression);
    }
}
