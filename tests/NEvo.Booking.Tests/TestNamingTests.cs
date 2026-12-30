using System.Reflection;
using System.Text.RegularExpressions;
using FluentAssertions;
using Xunit;

namespace NEvo.Booking.Tests;

/// <summary>
/// AC13: every test of this project is named <c>UnitOfWork_StateUnderTest_ExpectedBehavior</c>. Tests that a class inherits are
/// checked where they are written.
/// </summary>
public sealed partial class TestNamingTests
{
    [Fact]
    public void TestMethods_OfThisAssembly_HaveThreeNameParts()
    {
        // Arrange
        const BindingFlags declared = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static
                                      | BindingFlags.DeclaredOnly;

        // Act: a theory and the SQL Server attributes are facts too.
        var tests = typeof(TestNamingTests).Assembly.GetTypes()
            .SelectMany(type => type.GetMethods(declared))
            .Where(method => method.IsDefined(typeof(FactAttribute), inherit: true))
            .ToList();
        var wrong = tests.Where(method => !ThreeParts().IsMatch(method.Name))
            .Select(method => $"{method.DeclaringType!.Name}.{method.Name}");

        // Assert
        tests.Should().HaveCountGreaterThan(200, "the check must see the tests of the project");
        wrong.Should().BeEmpty("a test is named UnitOfWork_StateUnderTest_ExpectedBehavior");
    }

    [Theory]
    [InlineData("Confirm_CanBeRepeated")]
    [InlineData("Confirm_OfAHold_ThatEndsNow_IsRefused")]
    [InlineData("Confirm__IsRefused")]
    public void ThreeParts_OfAnotherNumberOfParts_DoesNotMatch(string name)
    {
        // Act
        var matches = ThreeParts().IsMatch(name);

        // Assert
        matches.Should().BeFalse();
    }

    [GeneratedRegex("^[A-Za-z0-9]+_[A-Za-z0-9]+_[A-Za-z0-9]+$")]
    private static partial Regex ThreeParts();
}
