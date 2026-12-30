using NEvo.Ddd.EventSourcing.Deciding;
using NEvo.Ddd.EventSourcing.Evolving;

namespace NEvo.Ddd.EventSourcing.Tests.Deciding;

public class AggregateDeciderExtractorTests
{
    [Fact]
    public void ExtractDeciders_DecisionMethodProducesAnEventDerivedEvent_ThrowsWithAClearMessage()
    {
        // act
        Action act = () => AggregateDeciderExtractor.ExtractDeciders(typeof(MisconfiguredAggregate)).ToList();

        // assert
        act.Should().Throw<DomainEventConfigurationException>()
            .WithMessage($"*{nameof(MisconfiguredAggregate.Create)}*")
            .WithMessage($"*{nameof(MessageDeciderOutput)}*");
    }

    [Fact]
    public void ExtractEvolvers_ApplyMethodTakesAnEventDerivedEvent_ThrowsWithAClearMessage()
    {
        // act
        Action act = () => AggregateEvolverExtractor.ExtractEvolvers(typeof(ApplyOnlyMisconfiguredAggregate)).ToList();

        // assert
        act.Should().Throw<DomainEventConfigurationException>()
            .WithMessage($"*{nameof(MessageAppliedEvent)}*");
    }
}
