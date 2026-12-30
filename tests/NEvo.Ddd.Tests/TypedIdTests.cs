namespace NEvo.Ddd.Tests;

public class TypedIdTests
{
    [Fact]
    public void From_PlainValue_ExposesValue()
    {
        // Arrange
        var value = Guid.NewGuid();

        // Act
        var id = Create<RoomId, Guid>(value);

        // Assert
        id.Value.Should().Be(value);
    }

    [Fact]
    public void Equals_SameValue_AreEqual()
    {
        // Arrange
        var value = Guid.NewGuid();

        // Act
        var first = RoomId.From(value);
        var second = RoomId.From(value);

        // Assert
        first.Should().Be(second);
        first.Should().NotBe(RoomId.From(Guid.NewGuid()));
    }

    [Fact]
    public void Interpolation_TypedId_ShowsPlainValue()
    {
        // Arrange
        var id = RoomId.From(Guid.NewGuid());

        // Act
        var text = $"maintenance:{id}";

        // Assert
        text.Should().Be($"maintenance:{id.Value}");
    }

    [Fact]
    public void FormattableToString_DirectCall_ReturnsPlainValue()
    {
        // Arrange
        IFormattable id = RoomId.From(Guid.NewGuid());

        // Act
        var text = id.ToString(null, null);

        // Assert
        text.Should().Be(((RoomId)id).Value.ToString());
    }

    [Fact]
    public void ToString_OverriddenAsDocumented_ReturnsPlainValueInConcatenation()
    {
        // Arrange
        var id = RoomId.From(Guid.NewGuid());

        // Act
        var text = "maintenance:" + id;

        // Assert
        text.Should().Be("maintenance:" + id.Value);
    }

    [Fact]
    public void Interpolation_IdWithoutToStringOverride_StillShowsPlainValue()
    {
        // Arrange
        var id = NumberId.From(42);

        // Act
        var text = $"{id}";

        // Assert
        text.Should().Be("42");
    }

    private static TSelf Create<TSelf, TValue>(TValue value)
        where TSelf : struct, ITypedId<TSelf, TValue>
        where TValue : notnull
        => TSelf.From(value);

    private readonly record struct RoomId(Guid Value) : ITypedId<RoomId, Guid>
    {
        public static RoomId From(Guid value) => new(value);

        public override string ToString() => Value.ToString()!;
    }

    private readonly record struct NumberId(int Value) : ITypedId<NumberId, int>
    {
        public static NumberId From(int value) => new(value);
    }
}
