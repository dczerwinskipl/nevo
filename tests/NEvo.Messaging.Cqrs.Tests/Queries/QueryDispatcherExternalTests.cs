using LanguageExt;
using Microsoft.Extensions.Options;
using NEvo.Messaging.Context;
using NEvo.Messaging.Cqrs.Queries;
using NEvo.Messaging.Dispatching.External;
using NEvo.Messaging.Handling;

namespace NEvo.Messaging.Cqrs.Tests.Queries;

public class QueryDispatcherExternalTests
{
    public record SampleQuery : Query<string>;

    private readonly Mock<IMessageProcessor> _processor = new();
    private readonly Mock<IMessageContextAccessor> _accessor = new();
    private readonly Mock<IExternalMessageDispatchStrategy> _strategy = new();

    public QueryDispatcherExternalTests()
    {
        _accessor.Setup(a => a.MessageContext).Returns(Mock.Of<IMessageContext>());
        _processor.Setup(p => p.ProcessMessageAsync(It.IsAny<IMessage<string>>(), It.IsAny<IMessageContext>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Either<Exception, string>.Right("local"));
        _strategy.Setup(s => s.DispatchAsync(It.IsAny<IMessage<string>>(), It.IsAny<IMessageContext>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Either<Exception, string>.Right("remote"));
    }

    [Theory]
    [InlineData(true, true, "remote")]
    [InlineData(false, true, "local")]
    [InlineData(true, false, "local")]
    public async Task ListedQuery_GoesToTheStrategyThatApplies(bool listed, bool applies, string expected)
    {
        _strategy.Setup(s => s.ShouldApply(It.IsAny<IMessage>())).Returns(applies);
        var configuration = new QueryDispatchStrategyConfiguration();
        if (listed)
        {
            configuration.ExternalTypes.Add(typeof(SampleQuery));
        }

        var dispatcher = new QueryDispatcher(_processor.Object, _accessor.Object, Mock.Of<IMessageContextProvider>(),
            [_strategy.Object], Options.Create(configuration));

        var result = await dispatcher.DispatchAsync(new SampleQuery(), CancellationToken.None);

        result.Match(Right: value => value, Left: ex => ex.Message).Should().Be(expected);
    }
}
