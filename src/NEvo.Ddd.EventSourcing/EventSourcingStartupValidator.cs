using Microsoft.Extensions.Options;
using NEvo.Ddd.EventSourcing.Deciding;
using NEvo.Messaging.Ddd;

namespace NEvo.Ddd.EventSourcing;

/// <summary>Carries no settings: validating it at start runs <see cref="EventSourcingStartupValidator"/>.</summary>
internal sealed class EventSourcingStartup;

/// <summary>
/// Refuses, at start, every registered aggregate whose decision or <c>Apply</c> methods use an event that derives from
/// <see cref="Event"/>, and every mapping or mapper of a state of such an aggregate. It reads the aggregates themselves, so
/// it covers those with hand-written handlers too.
/// </summary>
internal sealed class EventSourcingStartupValidator(
    IOptions<AggregateExtractorConfiguration> configuration,
    DomainEventStartupValidator domainEvents,
    StateRegistrationCheck states)
    : IValidateOptions<EventSourcingStartup>
{
    public ValidateOptionsResult Validate(string? name, EventSourcingStartup options)
    {
        MessageEvents.ThrowIfUsed(configuration.Value.AggregateTypes);

        // The mistakes of the domain event dispatch are reported first.
        if (domainEvents.Error is { } error)
        {
            throw error;
        }

        states.ThrowIfAny();
        return ValidateOptionsResult.Success;
    }
}
