using Microsoft.Extensions.Options;
using NEvo.Ddd.EventSourcing.Deciding;

namespace NEvo.Ddd.EventSourcing;

/// <summary>Carries no settings: validating it at start runs <see cref="EventSourcingStartupValidator"/>.</summary>
internal sealed class EventSourcingStartup;

/// <summary>
/// Refuses, at start, every registered aggregate whose decision or <c>Apply</c> methods use an event that derives from
/// <see cref="Event"/>. It reads the aggregates themselves, so it covers those with hand-written handlers too.
/// </summary>
internal sealed class EventSourcingStartupValidator(IOptions<AggregateExtractorConfiguration> configuration)
    : IValidateOptions<EventSourcingStartup>
{
    public ValidateOptionsResult Validate(string? name, EventSourcingStartup options)
    {
        MessageEvents.ThrowIfUsed(configuration.Value.AggregateTypes);
        return ValidateOptionsResult.Success;
    }
}
