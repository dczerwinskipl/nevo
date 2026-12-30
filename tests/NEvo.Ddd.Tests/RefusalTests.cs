namespace NEvo.Ddd.Tests;

public class RefusalTests
{
    [Fact]
    public void Constructor_CodeAndMessage_ExposesBoth()
    {
        // Arrange
        const string code = "room.closed";
        const string message = "The room is closed.";

        // Act
        var refusal = new Refusal(code, message);

        // Assert
        refusal.Code.Should().Be(code);
        refusal.Message.Should().Be(message);
    }

    [Fact]
    public void Equals_SameCodeAndMessage_AreEqual()
    {
        // Arrange
        var refusal = new Refusal("room.closed", "The room is closed.");

        // Act
        var same = new Refusal("room.closed", "The room is closed.");

        // Assert
        same.Should().Be(refusal);
        refusal.Should().NotBe(refusal with { Code = "room.full" });
        refusal.Should().NotBe(refusal with { Message = "Closed." });
    }
}
