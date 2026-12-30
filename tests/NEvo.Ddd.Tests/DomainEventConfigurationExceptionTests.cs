namespace NEvo.Ddd.Tests;

public class DomainEventConfigurationExceptionTests
{
    [Fact]
    public void Constructor_Message_IsInvalidOperationExceptionWithThatMessage()
    {
        // Arrange
        const string message = "The check is missing.";

        // Act
        var exception = new DomainEventConfigurationException(message);

        // Assert
        exception.Should().BeAssignableTo<InvalidOperationException>();
        exception.Message.Should().Be(message);
    }
}
