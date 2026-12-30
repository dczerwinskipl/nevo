using System.Reflection;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace NEvo.Messaging.Ddd.Tests;

public class PackageTests
{
    [Fact]
    public void ProjectFile_NEvoMessagingDdd_ReferencesOnlyDddAndMessaging()
    {
        // Arrange
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "NEvo.sln")))
            root = root.Parent;
        var project = XDocument.Load(Path.Combine(root!.FullName, "src", "NEvo.Messaging.Ddd", "NEvo.Messaging.Ddd.csproj"));

        // Act
        var references = project.Descendants("ProjectReference")
            .Select(reference => Path.GetFileName(reference.Attribute("Include")!.Value.Replace('\\', '/')));

        // Assert
        references.Should().BeEquivalentTo("NEvo.Ddd.csproj", "NEvo.Messaging.csproj");
        project.Descendants("PackageReference").Should().BeEmpty();
        project.Descendants("FrameworkReference").Should().BeEmpty();
    }

    /// <summary>R8: test names have the form UnitOfWork_StateUnderTest_ExpectedBehavior.</summary>
    [Fact]
    public void TestMethods_InThisAssembly_HaveThreeNameParts()
    {
        // Arrange
        var threeParts = new Regex("^[^_]+_[^_]+_[^_]+$");

        // Act
        var names = typeof(PackageTests).Assembly.GetTypes()
            .SelectMany(type => type.GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
            .Where(method => method.IsDefined(typeof(FactAttribute), inherit: true))
            .Select(method => method.Name)
            .ToList();

        // Assert
        names.Should().NotBeEmpty();
        names.Should().OnlyContain(name => threeParts.IsMatch(name));
    }
}
