using NEvo.Messaging.Attributes;
using NEvo.Messaging.Events;
using NEvo.Messaging.Outbox;
using System.Globalization;

namespace NEvo.Messaging.Tests.Outbox;

public class OrderKeyTests
{
    private record NoKey(int Number) : Event;
    private record Plain([property: PartitionKey] int Number) : Event;
    private record Typed([property: PartitionKey(Type = "room")] Guid Room) : Event;
    private record Text([property: PartitionKey(Type = "room")] string? Name) : Event;
    private record Amount([property: PartitionKey] decimal Value) : Event;
    private record Moment([property: PartitionKey] DateTime At) : Event;
    private record Derived(int Number) : Plain(Number);
    private record Two([property: PartitionKey] int First, [property: PartitionKey] int Second) : Event;

    private record Hidden : Event
    {
        [PartitionKey]
        private int Number => 5;
    }

    [Fact]
    public void AnEventWithoutTheAttribute_HasNoOrder() => OrderKey.Of(new NoKey(1)).Should().BeNull();

    [Fact]
    public void TheValueIsTheKey() => OrderKey.Of(new Plain(7)).Should().Be("7");

    [Fact]
    public void WithAType_TheKeyIsTypeAndValue()
    {
        var id = Guid.NewGuid();

        OrderKey.Of(new Typed(id)).Should().Be($"room:{id}");
    }

    [Fact]
    public void WithoutAValue_ThereIsNoOrder() => OrderKey.Of(new Text(null)).Should().BeNull();

    [Fact]
    public void AnInheritedAndANonPublicProperty_GiveTheKey()
    {
        OrderKey.Of(new Derived(3)).Should().Be("3");
        OrderKey.Of(new Hidden()).Should().Be("5");
    }

    [Fact]
    public void TheKeyDoesNotDependOnTheCulture_AndKeepsTheWholeMoment()
    {
        var culture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new CultureInfo("pl-PL");
        try
        {
            OrderKey.Of(new Amount(1.5m)).Should().Be("1.5");
            OrderKey.Of(new Moment(new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc).AddTicks(1)))
                .Should().Be("2026-01-02T03:04:05.0000001Z");
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }
    }

    [Fact]
    public void TwoKeyProperties_AreAnError()
    {
        var key = () => OrderKey.Of(new Two(1, 2));

        key.Should().Throw<InvalidOperationException>().WithMessage("*First, Second*");
    }
}
