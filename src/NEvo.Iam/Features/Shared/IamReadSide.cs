using Microsoft.EntityFrameworkCore;
using NEvo.Authorization;
using NEvo.Authorization.Extensibility;
using NEvo.Core;
using NEvo.Iam.Management;

namespace NEvo.Iam.Features;

/// <summary>
/// The read side shared by the query slices: a query checks its permission with the local provider and reads through its
/// own read-only, non-tracking <see cref="IamDbContext"/> from <see cref="IDbContextFactory{TContext}"/> (never enlisted,
/// never written). A store failure is a <c>Left</c>.
/// </summary>
internal sealed class IamReadSide(IDbContextFactory<IamDbContext> contexts, IAuthorizer authorizer)
{
    private readonly IDbContextFactory<IamDbContext> _contexts = Check.Null(contexts);
    private readonly IAuthorizer _authorizer = Check.Null(authorizer);

    public async Task<Either<Exception, T>> ReadAsync<T>(PermissionDescriptor permission, Func<IamDbContext, Task<T>> read, CancellationToken cancellationToken)
    {
        Check.Null(read);
        if ((await _authorizer.For(permission).EnsureGrantedAsync(cancellationToken)).Failed(out var denied, out _))
            return denied;

        try
        {
            await using var db = await _contexts.CreateDbContextAsync(cancellationToken);
            db.ChangeTracker.QueryTrackingBehavior = QueryTrackingBehavior.NoTracking;
            return await read(db);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            return exception;
        }
    }

    /// <summary>Stored constraints as their wire form, values in ordinal order.</summary>
    public static ScopeDto ToDto(IReadOnlyDictionary<string, ScopeConstraint> constraints)
        => new(constraints.ToDictionary(
            c => c.Key,
            c => c.Value switch
            {
                ScopeConstraint.Values values => new ScopeValueDto([.. values.Items.Order(StringComparer.Ordinal)], false),
                ScopeConstraint.Unrestricted => ScopeValueDto.All,
                _ => throw new NotSupportedException("Unknown scope constraint kind.")
            },
            StringComparer.Ordinal));
}
