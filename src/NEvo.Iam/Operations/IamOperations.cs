using Microsoft.Extensions.DependencyInjection;
using NEvo.Core;
using NEvo.EntityFramework.Transactions;
using NEvo.Iam.Outcomes;
using NEvo.Messaging.Context;

namespace NEvo.Iam.Operations;

/// <summary>
/// <see cref="IIamOperations"/> for interactive and hosted operations: allocates the entry first, joins the caller's
/// coordinator transaction on <see cref="IamPersistence.StoreKey"/> or opens one, and owns the outcome tree when it is the
/// outermost boundary.
/// </summary>
internal sealed class IamOperations(IServiceProvider services, IamRuntime runtime) : IIamOperations
{
    private readonly IServiceProvider _services = Check.Null(services);
    private readonly IamRuntime _runtime = Check.Null(runtime);

    public async Task<Either<Exception, TResult>> RunAsync<TResult>(
        string operation,
        Func<IamOperationContext, CancellationToken, Task<Either<Exception, TResult>>> body,
        CancellationToken cancellationToken)
    {
        Check.NullOrEmpty(operation);
        Check.Null(body);

        IamBoundaryNode? owned = null;
        if (IamOutcomeCollector.Position is null)
            owned = IamOutcomeCollector.EnterBoundary(out _);

        var messageContext = _services.GetService<IMessageContextAccessor>()?.MessageContext;
        var entry = _runtime.Allocate(operation, _services, messageContext, null);

        Either<Exception, TResult>? own = null;
        Either<Exception, TResult> result;
        try
        {
            var coordinator = _services.GetRequiredService<IEfTransactionCoordinator>();
            if (coordinator.CurrentTransaction is { } active)
            {
                if (!string.Equals(active.StoreKey, IamPersistence.StoreKey, StringComparison.Ordinal))
                {
                    result = new EfTransactionGuaranteeException(
                        $"IAM operation '{operation}' cannot join the active transaction on store '{active.StoreKey}'; IAM writes run only on store '{IamPersistence.StoreKey}'.");
                }
                else
                {
                    var context = _services.GetRequiredService<IamDbContext>();
                    entry.MarkInvoked(active);
                    result = await _runtime.ExecuteScopeAsync(entry, context, () => body(entry.ToContext(), cancellationToken), cancellationToken);
                    own = result;
                    result.IfLeft(error => active.MarkRollbackOnly(error));
                }
            }
            else
            {
                result = await coordinator.ExecuteInTransactionAsync(
                    new EfTransactionOptions(StoreKey: IamPersistence.StoreKey),
                    async (transaction, token) =>
                    {
                        var context = _services.GetRequiredService<IamDbContext>();
                        entry.MarkInvoked(transaction);
                        var scoped = await _runtime.ExecuteScopeAsync(entry, context, () => body(entry.ToContext(), token), token);
                        own = scoped;
                        return scoped;
                    },
                    cancellationToken);
            }
        }
        catch (Exception exception)
        {
            result = exception;
        }

        entry.Complete((own ?? result).LeftOrNull(), duplicate: false, _runtime.Now);

        if (owned is not null)
            await _runtime.FinishOwnerAsync(owned, result.LeftOrNull());

        return result;
    }
}
