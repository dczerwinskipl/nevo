using System.Reflection;
using System.Xml.Linq;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using NEvo.Authorization;
using NEvo.Messaging.Cqrs.Commands;
using NEvo.Messaging.Cqrs.Queries;
using NEvo.Messaging.Events;
using NEvo.Messaging.Handling;
using Shop.Accounts;
using Shop.Accounts.Domain;
using Shop.Configuration;
using Shop.Invoicing;
using Shop.Refunds;
using Shop.Refunds.Authorization;
using Shop.Refunds.Domain;
using Shop.Refunds.Persistence;
using Shop.Refunds.UseCases;
using Shop.Wallets;
using Xunit;

namespace NEvo.Examples.Concepts.Tests;

/// <summary>
/// No example takes code from another one (read from every project file under <c>examples</c>, hosts outside the solution
/// too), and the modules of Concepts keep their layout and register their handlers. The types are checked by their
/// signatures, not by method bodies. The modules of the other examples are checked in their own test projects.
/// </summary>
public sealed class ExampleArchitectureTests
{
    private static readonly Assembly Concepts = typeof(RefundsModule).Assembly;

    private static readonly string[] Modules = ["Ordering", "Refunds", "Accounts", "Invoicing", "Wallets", "Configuration"];

    [Fact]
    public void ProjectFiles_OfEveryExample_TakeNothingFromAnotherExample()
    {
        // Arrange
        var examples = Examples();
        var projects = Directory.GetFiles(examples, "*.csproj", SearchOption.AllDirectories);

        // Act
        var offenders = projects.SelectMany(path => TakenFromAnotherExample(examples, path, XDocument.Load(path)));

        // Assert
        projects.Select(path => Example(examples, path)).Distinct().Should()
            .Contain(["BookingSystem", "Concepts", "EventSourcing", "IamConsole"]);
        offenders.Should().BeEmpty();
    }

    [Theory]
    [InlineData("ProjectReference", "../../BookingSystem/Defaults/Defaults.csproj")]
    [InlineData("Compile", "..\\..\\IamConsole\\Host\\Mail.cs")]
    [InlineData("Compile", "$(MSBuildThisFileDirectory)../../BookingSystem/Domain/Period.cs")]
    [InlineData("Compile", "$(MSBuildProjectDirectory)/../../BookingSystem/Domain/Period.cs")]
    [InlineData("Compile", "$(BookingRoot)Period.cs")]
    public void TakenFromAnotherExample_APathIntoAnotherExample_IsFound(string item, string include)
    {
        // Arrange
        var examples = Examples();
        var path = Path.Combine(examples, "EventSourcing", "Api", "Api.csproj");
        var project = new XDocument(new XElement("Project", new XElement("ItemGroup", new XElement(item, new XAttribute("Include", include)))));

        // Act
        var offenders = TakenFromAnotherExample(examples, path, project);

        // Assert
        offenders.Should().ContainSingle();
    }

    [Fact]
    public void AddModule_HandlersOfTheModules_RegistersEveryOne()
    {
        // Arrange
        var services = new ServiceCollection();
        services.AddRefunds().AddAccounts().AddInvoicing().AddWallets().AddConfiguration();
        using var provider = services.BuildServiceProvider();
        var registered = provider.GetRequiredService<IOptions<MessageHandlerExtractorConfiguration>>().Value.Handlers;

        // Act
        var missing = ModuleHandlers().Where(handler => !registered.Contains(handler));

        // Assert
        ModuleHandlers().Should().Contain(typeof(ApproveRefundHandler));
        missing.Should().BeEmpty();
    }

    [Fact]
    public void AddModule_WithoutTheModuleOfAHandler_LeavesItMissing()
    {
        // Arrange
        var services = new ServiceCollection();
        services.AddAccounts().AddInvoicing().AddWallets().AddConfiguration();
        using var provider = services.BuildServiceProvider();
        var registered = provider.GetRequiredService<IOptions<MessageHandlerExtractorConfiguration>>().Value.Handlers;

        // Act
        var missing = ModuleHandlers().Where(handler => !registered.Contains(handler));

        // Assert
        missing.Should().BeEquivalentTo([typeof(ApproveRefundHandler), typeof(RenameShopHandler)]);
    }

    [Fact]
    public void ModuleTypes_Signatures_TakeNoServiceProvider()
    {
        // Act
        var offenders = ModuleTypes().Where(TakesServiceProvider);

        // Assert
        offenders.Should().BeEmpty();
    }

    [Fact]
    public void TakesServiceProvider_ATypeThatTakesIt_IsFound()
    {
        // Act
        var found = TakesServiceProvider(typeof(TakingTheProvider));

        // Assert
        found.Should().BeTrue();
    }

    [Fact]
    public void AuthorizationTypes_OfTheModules_StandInAnAuthorizationNamespace()
    {
        // Act
        var misplaced = Concepts.GetTypes().Where(IsMisplacedAuthorizationType);

        // Assert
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

    [Fact]
    public void Domain_Signatures_TakeNothingOfMessagingPersistenceOrAuthorization()
    {
        // Arrange
        var domain = ModuleTypes().Where(type => type.Namespace!.Split('.').Contains("Domain")).ToList();

        // Act
        var offenders = domain.SelectMany(type => ForbiddenTypes(type, OwnDomain(type)));

        // Assert
        domain.Should().Contain(typeof(RefundOrder));
        offenders.Should().BeEmpty();
    }

    [Fact]
    public void ForbiddenTypes_ADomainTypeThatPublishes_IsFound()
    {
        // Act
        var found = ForbiddenTypes(typeof(Publishing), "Shop.Refunds.Domain");

        // Assert
        found.Should().Contain(typeof(IEventPublisher));
    }

    [Theory]
    [InlineData(typeof(HoldingItsDbContext), typeof(RefundsDbContext))]
    [InlineData(typeof(TakingItsBindings), typeof(RefundBindings))]
    [InlineData(typeof(HoldingItsHandler), typeof(ApproveRefundHandler))]
    [InlineData(typeof(HoldingATypeOfAnotherModule), typeof(AccountEntry))]
    public void ForbiddenTypes_ADomainTypeUsingMoreThanItsOwnDomain_IsFound(Type type, Type used)
    {
        // Act
        var found = ForbiddenTypes(type, "Shop.Refunds.Domain");

        // Assert
        found.Should().Contain(used);
    }

    private static string Examples()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(directory!.FullName, "NEvo.sln")))
        {
            directory = directory.Parent;
        }

        return Path.Combine(directory.FullName, "examples");
    }

    private static string Example(string examples, string path) =>
        Path.GetRelativePath(examples, path).Split(Path.DirectorySeparatorChar)[0];

    // Every item that names a file: project references, linked sources, content, resources and imports.
    private static IEnumerable<string> TakenFromAnotherExample(string examples, string path, XDocument project)
    {
        foreach (var include in project.Descendants().Select(e => e.Attribute("Include")?.Value ?? e.Attribute("Project")?.Value))
        {
            if (include is null)
            {
                continue;
            }

            var directory = Path.GetDirectoryName(path)!;
            var file = include
                .Replace("$(MSBuildThisFileDirectory)", directory + "/")
                .Replace("$(MSBuildProjectDirectory)", directory);
            if (file.Contains("$("))
            {
                yield return $"{Path.GetFileName(path)} takes {include}, which cannot be checked";
                continue;
            }

            if (!(file.Contains('/') || file.Contains('\\')))
            {
                continue;
            }

            var target = Path.GetFullPath(file.Replace('\\', '/'), directory);
            var example = Example(examples, target);
            if (example != ".." && example != Example(examples, path))
            {
                yield return $"{Path.GetFileName(path)} takes {include}";
            }
        }
    }

    private static IEnumerable<Type> ModuleTypes() => Concepts.GetTypes()
        .Where(type => Modules.Any(module => type.Namespace == $"Shop.{module}" || type.Namespace?.StartsWith($"Shop.{module}.") == true));

    private static IEnumerable<Type> ModuleHandlers() => ModuleTypes().Where(type => !type.IsAbstract && type.GetInterfaces().Any(
        i => i.IsGenericType && new[] { typeof(ICommandHandler<>), typeof(ICommandHandler<,>), typeof(IQueryHandler<,>), typeof(IEventHandler<>) }
            .Contains(i.GetGenericTypeDefinition())));

    private const BindingFlags Declared = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static
                                          | BindingFlags.DeclaredOnly;

    private static bool TakesServiceProvider(Type type) => type.GetConstructors(Declared).Cast<MethodBase>()
        .Concat(type.GetMethods(Declared))
        .SelectMany(method => method.GetParameters())
        .Any(parameter => parameter.ParameterType == typeof(IServiceProvider));

    private static bool IsMisplacedAuthorizationType(Type type) =>
        (typeof(IPermissionDefinition).IsAssignableFrom(type)
         || typeof(IScopeBindingProvider).IsAssignableFrom(type)
         || type.GetFields(Declared).Any(field => field.IsStatic && field.FieldType.IsGenericType
                                                  && field.FieldType.GetGenericTypeDefinition() == typeof(ScopeDimension<>)))
        && type.Namespace?.EndsWith(".Authorization", StringComparison.Ordinal) != true;

    // "Shop.Wallets.Domain" of Shop.Wallets.Domain.Services.
    private static string OwnDomain(Type type) => string.Join('.', type.Namespace!.Split('.').Take(3));

    private static IEnumerable<Type> ForbiddenTypes(Type type, string ownDomain)
    {
        var used = type.GetConstructors(Declared).Cast<MethodBase>().Concat(type.GetMethods(Declared))
            .SelectMany(method => method.GetParameters().Select(parameter => parameter.ParameterType))
            .Concat(type.GetMethods(Declared).Select(method => method.ReturnType))
            .Concat(type.GetProperties(Declared).Select(property => property.PropertyType))
            .Concat(type.GetFields(Declared).Select(field => field.FieldType))
            .Concat(type.GetInterfaces())
            .Append(type.BaseType ?? typeof(object));

        return used.SelectMany(Unwrapped).Where(usedType => IsTechnical(usedType) || IsBeyond(usedType, ownDomain));
    }

    private static IEnumerable<Type> Unwrapped(Type type) =>
        type.IsGenericType ? type.GetGenericArguments().SelectMany(Unwrapped).Append(type) : [type];

    // Of the examples a domain knows its own Domain only: no Persistence, Authorization, UseCases or Integration of its module,
    // and nothing of another module.
    private static bool IsBeyond(Type used, string ownDomain) =>
        (used.Namespace == "Shop" || used.Namespace?.StartsWith("Shop.", StringComparison.Ordinal) == true)
        && used.Namespace != ownDomain
        && !used.Namespace.StartsWith($"{ownDomain}.", StringComparison.Ordinal);

    // NEvo.Ddd is the building block of a domain; these are not.
    private static bool IsTechnical(Type type) =>
        new[] { "NEvo.Messaging", "NEvo.Authorization", "NEvo.EntityFramework", "NEvo.Audit", "Microsoft.EntityFrameworkCore" }
            .Any(prefix => type.Namespace?.StartsWith(prefix, StringComparison.Ordinal) == true);

    private sealed class TakingTheProvider(IServiceProvider services)
    {
        public IServiceProvider Services { get; } = services;
    }

    private sealed class MisplacedPermission : IPermissionDefinition
    {
        public static PermissionDescriptor Descriptor { get; } = Permission.Define("test.misplaced", "Test");
    }

    private sealed class MisplacedScope
    {
        public static readonly ScopeDimension<Guid> Dimension = new("test");
    }

    private sealed class HoldingItsDbContext
    {
        public RefundsDbContext? Db { get; set; }
    }

    private sealed class TakingItsBindings(RefundBindings bindings)
    {
        public override string ToString() => bindings.ToString()!;
    }

    private sealed class HoldingItsHandler
    {
        public ApproveRefundHandler? Handler { get; set; }
    }

    private sealed class HoldingATypeOfAnotherModule
    {
        public List<AccountEntry> Entries { get; } = [];
    }

    private sealed class Publishing(IEventPublisher events)
    {
        public IEventPublisher Events { get; } = events;
    }
}
