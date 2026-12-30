using NEvo.Ddd;
using NEvo.Messaging.Events;

namespace NEvo.Messaging.Ddd;

/// <summary>The mapper of one aggregate, resolved from the scope of the dispatch.</summary>
internal sealed record IntegrationEventMapperRegistration(
    Type Aggregate,
    Func<IServiceProvider, IReadOnlyList<IDomainEvent>, IEnumerable<Event>> Map);
