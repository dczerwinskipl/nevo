using System.Runtime.CompilerServices;
using System.Xml.Linq;

namespace NEvo.Ddd.Tests;

/// <summary>AC1, R18: the package a domain project uses brings nothing else.</summary>
public class PackageBoundaryTests
{
    [Theory]
    [InlineData("ProjectReference")]
    [InlineData("PackageReference")]
    [InlineData("FrameworkReference")]
    public void ProjectFile_NEvoDdd_HasNoReference(string element)
    {
        // Arrange
        var project = XDocument.Load(Path.Combine(RepositoryRoot(), "src", "NEvo.Ddd", "NEvo.Ddd.csproj"));

        // Act
        var references = project.Descendants(element);

        // Assert
        references.Should().BeEmpty();
    }

    [Fact]
    public void InternalsVisibleTo_NEvoDdd_NamesOnlyTheCheckTheDispatcherAndTheTests()
    {
        // Arrange
        var assembly = typeof(IDomainEvent).Assembly;

        // Act
        var friends = assembly.GetCustomAttributes(typeof(InternalsVisibleToAttribute), inherit: false)
            .Cast<InternalsVisibleToAttribute>()
            .Select(attribute => attribute.AssemblyName);

        // Assert
        friends.Should().BeEquivalentTo("NEvo.Messaging.Ddd", "NEvo.Ddd.EntityFramework", "NEvo.Ddd.Tests");
    }

    private static string RepositoryRoot()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "NEvo.sln")))
            root = root.Parent;
        root.Should().NotBeNull("the tests run inside the repository");
        return root!.FullName;
    }
}
