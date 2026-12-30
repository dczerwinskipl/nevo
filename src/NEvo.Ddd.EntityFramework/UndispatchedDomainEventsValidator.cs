using Microsoft.Extensions.DependencyInjection;
using NEvo.EntityFramework.Transactions;
using NEvo.Transactions.Extensibility;

namespace NEvo.Ddd.EntityFramework;

/// <summary>
/// The check before the commit: no aggregate the transaction saved, and none a checked context of it tracks, may still have
/// domain events.
/// </summary>
internal sealed class UndispatchedDomainEventsValidator(
    IServiceProvider services,
    IEnumerable<DomainEventCheckRegistration> registrations) : ITransactionValidator
{
    public Task<Either<Exception, Unit>> ValidateAsync(ITransactionBoundary transaction, CancellationToken cancellationToken)
    {
        Either<Exception, Unit> result = Unit.Default;
        if (Find(transaction) is { } active)
        {
            var forgotten = Aggregates(active)
                .SelectMany(aggregate => aggregate.DomainEvents.Select(
                    domainEvent => $"'{domainEvent.GetType().FullName}' of '{aggregate.GetType().FullName}'"))
                .Distinct()
                .ToList();
            if (forgotten.Count > 0)
            {
                result = new UndispatchedDomainEventsException(
                    $"Domain events were never dispatched: {string.Join(", ", forgotten)}. "
                    + "Dispatch the aggregate before the transaction commits.");
            }
        }

        return Task.FromResult(result);
    }

    public void Abandon(ITransactionBoundary transaction)
    {
        if (Find(transaction) is not { } active)
        {
            return;
        }

        // The change these events tell about is rolled back, so they never happened.
        foreach (var aggregate in Aggregates(active))
        {
            aggregate.TakeDomainEvents();
        }

        TransactionAggregates.Forget(active);
    }

    private EfTransaction? Find(ITransactionBoundary transaction)
        => services.GetService<IEfTransactionCoordinator>()?.CurrentTransaction is EfTransaction active
           && active.TransactionId == transaction.TransactionId
            ? active
            : null;

    private IDomainEventSource[] Aggregates(EfTransaction transaction)
    {
        var tracked = transaction.Participants
            .Where(context => registrations.Any(registration => registration.ContextType.IsInstanceOfType(context)))
            .SelectMany(context => context.ChangeTracker.Entries<IDomainEventSource>())
            .Select(entry => entry.Entity);

        return TransactionAggregates.Of(transaction)
            .Concat(tracked)
            .Distinct<IDomainEventSource>(ReferenceEqualityComparer.Instance)
            .ToArray();
    }
}
