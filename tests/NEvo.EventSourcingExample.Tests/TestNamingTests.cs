using System.Reflection;
using System.Text.RegularExpressions;
using FluentAssertions;
using Xunit;

namespace NEvo.EventSourcingExample.Tests;

/// <summary>R44: every test of an example is named <c>What_When_Expected</c>.</summary>
public sealed partial class TestNamingTests
{
    [Fact]
    public void TestMethods_OfThisAssembly_HaveThreeNameParts()
    {
        // Arrange
        const BindingFlags declared = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static
                                      | BindingFlags.DeclaredOnly;

        // Act
        var tests = typeof(TestNamingTests).Assembly.GetTypes()
            .SelectMany(type => type.GetMethods(declared))
            .Where(method => method.IsDefined(typeof(FactAttribute), inherit: true))
            .Select(method => method.Name)
            .ToList();

        // Assert
        tests.Should().NotBeEmpty().And.OnlyContain(name => ThreeParts().IsMatch(name));
    }

    [Theory]
    [InlineData("Approve_IsRefused")]
    [InlineData("Approve_without_a_token")]
    public void ThreeParts_NameOfAnotherNumberOfParts_DoesNotMatch(string name)
    {
        // Act
        var matches = ThreeParts().IsMatch(name);

        // Assert
        matches.Should().BeFalse();
    }

    [GeneratedRegex("^[A-Za-z0-9]+_[A-Za-z0-9]+_[A-Za-z0-9]+$")]
    private static partial Regex ThreeParts();
}
