using System.Reflection;
using System.Text.RegularExpressions;

namespace NEvo.Ddd.Tests;

/// <summary>R8: test names have the form UnitOfWork_StateUnderTest_ExpectedBehavior.</summary>
public class TestNamingTests
{
    [Fact]
    public void TestMethods_InThisAssembly_HaveThreeNameParts()
    {
        // Arrange
        var threeParts = new Regex("^[^_]+_[^_]+_[^_]+$");

        // Act
        var names = typeof(TestNamingTests).Assembly.GetTypes()
            .SelectMany(type => type.GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
            .Where(method => method.IsDefined(typeof(FactAttribute), inherit: true))
            .Select(method => method.Name)
            .ToList();

        // Assert
        names.Should().NotBeEmpty();
        names.Should().OnlyContain(name => threeParts.IsMatch(name));
    }
}
