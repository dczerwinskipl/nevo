using System.Reflection;
using NEvo.Authorization;

namespace NEvo.Iam.AdminUi.Tests;

/// <summary>
/// The layout of the host of the IAM console, by types. It stands here because both need the compiled console, so neither
/// is in NEvo.sln. The host has no module and no handler of its own.
/// </summary>
public sealed class IamConsoleArchitectureTests
{
    [Fact]
    public void AuthorizationTypes_OfTheConsoleHost_StandInItsAuthorizationNamespace()
    {
        // Arrange
        var types = Assembly.Load("NEvo.IamConsole.Host").GetTypes();

        // Act
        var misplaced = types.Where(IsMisplacedAuthorizationType);

        // Assert
        types.Where(typeof(IPermissionDefinition).IsAssignableFrom).Should().HaveCount(4);
        misplaced.Should().BeEmpty();
    }

    [Theory]
    [InlineData(typeof(MisplacedPermission))]
    [InlineData(typeof(MisplacedScope))]
    public void IsMisplacedAuthorizationType_APermissionOrScopeElsewhere_IsFound(Type type)
    {
        // Act
        var found = IsMisplacedAuthorizationType(type);

        // Assert
        found.Should().BeTrue();
    }

    private static bool IsMisplacedAuthorizationType(Type type) =>
        (typeof(IPermissionDefinition).IsAssignableFrom(type)
         || type.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
             .Any(field => field.FieldType.IsGenericType && field.FieldType.GetGenericTypeDefinition() == typeof(ScopeDimension<>)))
        && type.Namespace?.EndsWith(".Authorization", StringComparison.Ordinal) != true;

    private sealed class MisplacedPermission : IPermissionDefinition
    {
        public static PermissionDescriptor Descriptor { get; } = Permission.Define("test.misplaced", "Test");
    }

    private sealed class MisplacedScope
    {
        public static readonly ScopeDimension<string> Dimension = new("test");
    }
}
