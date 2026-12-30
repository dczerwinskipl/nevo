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
        var transactional = services.GetService<EfStoreRegistry>()?.ContextTypes ?? [];
        var @checked = registrations.Select(registration => registration.ContextType).ToHashSet();

        var errors = @checked
            .Where(type => !transactional.Contains(type))
            .Select(type => $"'{type.FullName}' has the domain event check but takes part in no NEvo transaction: "
                            + "register it with AddTransactionalDbContext, or remove AddDomainEventCheck.")
            .ToList();

        // A coordinator-enlisted context resolves a connection scope which is only IAsyncDisposable. Nothing was opened, so
        // disposal completes at once.
        var scope = services.CreateAsyncScope();
        try
        {
            errors.AddRange(transactional.Where(type => !@checked.Contains(type))
                .SelectMany(type => Unchecked(scope.ServiceProvider, type)));
        }
        finally
        {
            scope.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }

        return errors.Count == 0
            ? ValidateOptionsResult.Success
            : throw new DomainEventConfigurationException(string.Join(Environment.NewLine, errors));
    }

    private static IEnumerable<string> Unchecked(IServiceProvider scopedServices, Type contextType)
    {
        var context = (DbContext)scopedServices.GetRequiredService(contextType);
        var aggregates = context.Model.GetEntityTypes()
            .Where(entity => typeof(IDomainEventSource).IsAssignableFrom(entity.ClrType))
            .Select(entity => $"'{entity.ClrType.FullName}'")
            .Distinct()
            .ToList();

        if (aggregates.Count > 0)
        {
            yield return $"'{contextType.FullName}' stores {string.Join(", ", aggregates)}, which collect domain events, and has "
                         + $"no check: call AddDomainEventCheck<{contextType.Name}>().";
        }
    }
}
