using System.Reflection;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace NEvo.Ddd.EntityFramework.Tests;

/// <summary>AC1, R18, R8: what the package reaches, and how its tests are named.</summary>
public class PackageTests
{
    [Fact]
    public void ProjectFile_NEvoDddEntityFramework_ReferencesOnlyDddAndEntityFramework()
    {
        // Arrange
        var project = Project("NEvo.Ddd.EntityFramework");

        // Act
        var references = References(project);
        var packages = XDocument.Load(project).Descendants("PackageReference");

        // Assert
        references.Select(Path.GetFileNameWithoutExtension).Should().BeEquivalentTo("NEvo.Ddd", "NEvo.EntityFramework");
        packages.Should().BeEmpty();
    }

    [Fact]
    public void ProjectGraph_NEvoDddEntityFramework_DoesNotReachMessaging()
    {
        // Arrange
        var pending = new Stack<string>([Project("NEvo.Ddd.EntityFramework")]);
        var reached = new System.Collections.Generic.HashSet<string>();

        // Act
        while (pending.TryPop(out var project))
        {
            if (reached.Add(Path.GetFileNameWithoutExtension(project)))
            {
                foreach (var reference in References(project))
                {
                    pending.Push(reference);
                }
            }
        }

        // Assert
        reached.Should().Contain("NEvo.Transactions").And.NotContain(name => name.StartsWith("NEvo.Messaging"));
    }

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

    private static string Project(string name)
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "NEvo.sln")))
            root = root.Parent;
        return Path.Combine(root!.FullName, "src", name, $"{name}.csproj");
    }

    private static IEnumerable<string> References(string project)
        => XDocument.Load(project).Descendants("ProjectReference")
            .Select(reference => Path.GetFullPath(Path.Combine(
                Path.GetDirectoryName(project)!, reference.Attribute("Include")!.Value.Replace('\\', '/'))));
}
