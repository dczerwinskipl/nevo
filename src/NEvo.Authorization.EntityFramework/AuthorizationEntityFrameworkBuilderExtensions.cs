using NEvo.Authorization.Extensibility;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace NEvo.Authorization;

public static class AuthorizationEntityFrameworkBuilderExtensions
{
    /// <summary>
    /// Registers <see cref="EntityFrameworkQueryExecutor"/> for EF Core <c>IAsyncQueryProvider</c> sources: lists via
    /// <c>AsAsyncEnumerable</c> with <c>await using</c> into <c>List&lt;T&gt;</c>, scalars via <c>IAsyncQueryProvider.ExecuteAsync</c>,
    /// bulk via <c>ExecuteDeleteAsync</c> / <c>ExecuteUpdateAsync</c>.
    /// </summary>
    public static NevoAuthorizationBuilder AddEntityFrameworkQueries(this NevoAuthorizationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Services.TryAddEnumerable(ServiceDescriptor.Singleton<IAuthorizedQueryExecutor, EntityFrameworkQueryExecutor>());
        return builder;
    }
}
