using LanguageExt;
using NEvo.Messaging.Cqrs.Commands;
using NEvo.Messaging.Events;

namespace NEvo.Ddd.EventSourcing.Tests.Mocks;

// A deliberately misconfigured aggregate: its decision method produces an event of the old
// form, which derives from Event. Used to prove that the check at start and the discovery
// refuse it.
public class MisconfiguredAggregate(Guid id) : IAggregateRoot<Guid>
{
    public Guid Id { get; set; } = id;

    public static Either<Exception, IEnumerable<MessageDeciderOutput>> Create(CreateMisconfiguredAggregate command)
        => new[] { new MessageDeciderOutput(command.MisconfiguredAggregateId) };
}

public record MisconfiguredAggregateCommand(Guid MisconfiguredAggregateId) : Command, IAggregateCommand<MisconfiguredAggregate, Guid>
{
    public Guid StreamId => MisconfiguredAggregateId;
}

public record CreateMisconfiguredAggregate(Guid MisconfiguredAggregateId) : MisconfiguredAggregateCommand(MisconfiguredAggregateId);

public record MessageDeciderOutput(Guid StreamId) : Event, IAggregateEvent<MisconfiguredAggregate, Guid>;

// No decision method, as for an aggregate with hand-written handlers: only Apply names the old event.
public class ApplyOnlyMisconfiguredAggregate(Guid id) : IAggregateRoot<Guid>
{
    public Guid Id { get; set; } = id;

    public static ApplyOnlyMisconfiguredAggregate Apply(MessageAppliedEvent @event) => new(@event.StreamId);
}

public record MessageAppliedEvent(Guid StreamId) : Event, IAggregateEvent<ApplyOnlyMisconfiguredAggregate, Guid>;
