using LanguageExt;
using NEvo.Audit;
using NEvo.Authorization;
using NEvo.Messaging.Context;
using NEvo.Transactions;
using Shop.Configuration.Authorization;
using Shop.Configuration.Persistence;
using static LanguageExt.Prelude;

namespace Shop.Configuration.UseCases;

// Direct use, without Messaging: an interactive service.
public sealed class FeatureFlagService(IAuditedExecutor audited, IAuthorizer authorizer)
{
    // Service-resolved: the flag store is resolved in the scope the engine chose; RequiresNew keeps the audited change even when
    // the caller later rolls back.
    public Task<Either<Exception, Unit>> ToggleAsync(string name, bool enabled, CancellationToken ct) =>
        authorizer.For<ManageConfiguration>().EnsureGrantedAsync(ct)
            .BindAsync(_ => audited.ExecuteAsync<ConfigDbContext, Unit>("configuration.toggle-flag", TransactionPolicy.RequiresNew,
                async (db, token) =>
                {
                    var flag = await db.FeatureFlags.FindAsync([name], token);
                    if (flag is null)
                        return Left<Exception, Unit>(new ResourceNotFoundException($"Flag '{name}' not found."));
                    flag.Enabled = enabled;
                    return Right<Exception, Unit>(unit);
                }, ct));
}
