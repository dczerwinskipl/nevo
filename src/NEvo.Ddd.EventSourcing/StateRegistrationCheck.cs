using Microsoft.Extensions.Options;
using NEvo.Ddd.EventSourcing.Deciding;
using NEvo.Messaging.Ddd;

namespace NEvo.Ddd.EventSourcing;

/// <summary>
/// Refuses a mapping or mapper of a class derived from a registered aggregate. Such a class is a state of the aggregate, and
/// events are dispatched for the aggregate that the command names, so it would never run.
/// </summary>
internal sealed class StateRegistrationCheck(
    IOptions<AggregateExtractorConfiguration> configuration,
    IEnumerable<IntegrationEventMapping> mappings,
    IEnumerable<IntegrationEventMapperRegistration> mappers)
{
    /// <exception cref="DomainEventConfigurationException">There is such a mapping or mapper.</exception>
    public void ThrowIfAny()
    {
        var errors = new List<string>();
        foreach (var registration in mappings.Concat<IntegrationEventRegistration>(mappers))
        {
            foreach (var aggregate in configuration.Value.AggregateTypes.Where(type => registration.Aggregate.IsSubclassOf(type)))
            {
                errors.Add($"{Describe(registration)} is registered for '{registration.Aggregate.FullName}', a state of the "
                           + $"event-sourced aggregate '{aggregate.FullName}', so it would never run. Register it for "
                           + $"'{aggregate.FullName}'.");
            }
        }

        if (errors.Count > 0)
        {
            throw new DomainEventConfigurationException(string.Join(Environment.NewLine, errors));
        }
    }

    private static string Describe(IntegrationEventRegistration registration) => registration switch
    {
        IntegrationEventMapping mapping => $"The mapping of '{mapping.DomainEvent.FullName}' to '{mapping.IntegrationEvent.FullName}'",
        IntegrationEventMapperRegistration mapper => $"The mapper '{mapper.Mapper.FullName}'",
        _ => throw new NotSupportedException(registration.GetType().FullName),
    };
}
