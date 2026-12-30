using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using NEvo.EntityFramework.Transactions;

namespace NEvo.Ddd.EntityFramework;

/// <summary>Carries no settings: validating it at start runs <see cref="DomainEventCheckStartupValidator"/>.</summary>
internal sealed class DomainEventCheckStartup;

/// <summary>Finds the contexts whose domain events the check would not see, and reports all of them at once.</summary>
internal sealed class DomainEventCheckStartupValidator(
    IEnumerable<DomainEventCheckRegistration> registrations,
    IServiceProvider services) : IValidateOptions<DomainEventCheckStartup>
{
    public ValidateOptionsResult Validate(string? name, DomainEventCheckStartup options)
    {
        var contextsInTransactions = services.GetService<EfStoreRegistry>()?.ContextTypes ?? [];
        var contextsWithCheck = registrations.Select(registration => registration.ContextType).ToHashSet();

        var errors = contextsWithCheck
            .Except(contextsInTransactions)
            .Select(type => $"'{type.FullName}' has the domain event check but takes part in no NEvo transaction: "
                            + "register it with AddTransactionalDbContext, or remove AddDomainEventCheck.")
            .ToList();

        // A coordinator-enlisted context resolves a connection scope which is only IAsyncDisposable. Nothing was opened, so
        // disposal completes at once.
        var scope = services.CreateAsyncScope();
        try
        {
            foreach (var contextType in contextsInTransactions.Except(contextsWithCheck))
            {
                var aggregates = AggregatesThatCollectEvents(scope.ServiceProvider, contextType);
                if (aggregates.Count > 0)
                {
                    var names = string.Join(", ", aggregates.Select(name => $"'{name}'"));
                    errors.Add($"'{contextType.FullName}' stores {names}, which collect domain events, and has no check: "
                               + $"call AddDomainEventCheck<{contextType.Name}>().");
                }
            }
        }
        finally
        {
            scope.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }

        if (errors.Count > 0)
        {
            throw new DomainEventConfigurationException(string.Join(Environment.NewLine, errors));
        }

        return ValidateOptionsResult.Success;
    }

    private static List<string?> AggregatesThatCollectEvents(IServiceProvider scopedServices, Type contextType)
    {
        var context = (DbContext)scopedServices.GetRequiredService(contextType);
        return context.Model.GetEntityTypes()
            .Where(entity => typeof(IDomainEventSource).IsAssignableFrom(entity.ClrType))
            .Select(entity => entity.ClrType.FullName)
            .Distinct()
            .ToList();
    }
}
