using NEvo.Messaging.Outbox;

namespace NEvo.Messaging.Tests.Outbox;

public class OutboxDeliveryOptionsTests
{
    [Fact]
    public void Route_AddsReceivers_ForExactlyThatType()
    {
        var options = new OutboxDeliveryOptions().Route(typeof(Exception), "a").Route(typeof(Exception), "b", "a");

        options.ReceiversOf(typeof(Exception)).Should().Equal("a", "b");
        options.ReceiversOf(typeof(ArgumentException)).Should().BeEmpty();
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    public void Route_RefusesAnEmptyReceiver(string receiver)
    {
        var route = () => new OutboxDeliveryOptions().Route(typeof(Exception), receiver);

        route.Should().Throw<ArgumentException>();
    }
}
