using LanguageExt;
using NEvo.Ddd.EventSourcing.Deciding;
using NEvo.Messaging.Cqrs.Commands;
using NEvo.Messaging.Events;

namespace NEvo.Ddd.EventSourcing.Tests.Deciding;

/// <summary>An event of the old form is refused before the command parameter of the method is looked at.</summary>
public class AggregateDeciderExtractorMessageEventTests
{
    [Fact]
    public void ExtractDeciders_MethodWithoutACommandReturnsAnEventDerivedEvent_ThrowsNamingMethodAndEvent()
    {
        // arrange
        var aggregateType = typeof(NoCommandAggregate);

        // act
        Action act = () => AggregateDeciderExtractor.ExtractDeciders(aggregateType).ToList();

        // assert
        act.Should().Throw<DomainEventConfigurationException>()
            .WithMessage($"*{nameof(NoCommandAggregate)}.{nameof(NoCommandAggregate.Create)}*")
            .WithMessage($"*{nameof(NoCommandMessageEvent)}*");
    }

    [Fact]
    public void ExtractDeciders_CommandIsTheSecondParameterOfAnEventDerivedDecision_ThrowsForTheEventNotTheOrder()
    {
        // arrange
        var aggregateType = typeof(LateCommandAggregate);

        // act
        Action act = () => AggregateDeciderExtractor.ExtractDeciders(aggregateType).ToList();

        // assert
        act.Should().Throw<DomainEventConfigurationException>()
            .WithMessage($"*{nameof(LateCommandAggregate)}.{nameof(LateCommandAggregate.Create)}*")
            .WithMessage($"*{nameof(LateCommandMessageEvent)}*");
    }

    private sealed class NoCommandAggregate : IAggregateRoot<Guid>
    {
        public Guid Id { get; init; }

        public static Either<Exception, IEnumerable<NoCommandMessageEvent>> Create(Guid streamId)
            => new[] { new NoCommandMessageEvent(streamId) };
    }

    private sealed record NoCommandMessageEvent(Guid StreamId) : Event, IAggregateEvent<NoCommandAggregate, Guid>;

    private sealed class LateCommandAggregate : IAggregateRoot<Guid>
    {
        public Guid Id { get; init; }

        public static Either<Exception, IEnumerable<LateCommandMessageEvent>> Create(Guid other, LateCommand command)
            => new[] { new LateCommandMessageEvent(command.StreamId) };
    }

    private sealed record LateCommand(Guid StreamId) : Command, IAggregateCommand<LateCommandAggregate, Guid>;

    private sealed record LateCommandMessageEvent(Guid StreamId) : Event, IAggregateEvent<LateCommandAggregate, Guid>;
}
