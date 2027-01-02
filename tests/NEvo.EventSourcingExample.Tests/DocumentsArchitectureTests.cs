using System.Reflection;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using NEvo.Authorization;
using NEvo.Ddd;
using NEvo.Ddd.EventSourcing;
using NEvo.EventSourcingExample.Documents.Api;
using NEvo.EventSourcingExample.Documents.Api.Authorization;
using NEvo.EventSourcingExample.Documents.Api.Domain;
using NEvo.EventSourcingExample.Documents.Api.UseCases;
using NEvo.Messaging.Cqrs.Queries;
using NEvo.Messaging.Handling;
using Xunit;

namespace NEvo.EventSourcingExample.Tests;

/// <summary>
/// The layout and registration of the Documents module, by types. Only signatures are read, not method bodies. The domain may
/// take the command and the identity of the caller as parameters of an aggregate method, which is the convention of
/// <c>NEvo.Ddd.EventSourcing</c>.
/// </summary>
public sealed class DocumentsArchitectureTests
{
    private static readonly Assembly Module = typeof(DocumentsModule).Assembly;

    [Fact]
    public void AddDocuments_QueryHandlersOfTheAssembly_RegistersEveryOne()
    {
        // Arrange
        var services = new ServiceCollection();
        services.AddDocuments();
        using var provider = services.BuildServiceProvider();
        var registered = provider.GetRequiredService<IOptions<MessageHandlerExtractorConfiguration>>().Value.Handlers;

        // Act
        var missing = QueryHandlers().Where(handler => !registered.Contains(handler));

        // Assert
        QueryHandlers().Should().NotBeEmpty();
        missing.Should().BeEmpty();
    }

    [Fact]
    public void Missing_AHandlerThatIsNotRegistered_IsFound()
    {
        // Act
        var missing = QueryHandlers().Where(handler => !new HashSet<Type>().Contains(handler));

        // Assert
        missing.Should().Contain(typeof(GetDocumentQueryHandler));
    }

    [Fact]
    public void ModuleAndEndpoints_Signatures_TakeNoServiceProvider()
    {
        // Act
        var offenders = Module.GetTypes().Where(TakesServiceProvider);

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
    public void AuthorizationTypes_OfTheModule_StandInTheAuthorizationNamespace()
    {
        // Act
        var misplaced = Module.GetTypes().Where(IsMisplacedAuthorizationType);

        // Assert
        misplaced.Should().BeEmpty();
    }

    [Fact]
    public void IsMisplacedAuthorizationType_APermissionElsewhere_IsFound()
    {
        // Act
        var found = IsMisplacedAuthorizationType(typeof(MisplacedPermission));

        // Assert
        found.Should().BeTrue();
    }

    [Fact]
    public void Domain_Signatures_TakeNothingButTheDocumentedException()
    {
        // Arrange
        var domain = Module.GetTypes().Where(type => type.Namespace == typeof(Document).Namespace).ToList();

        // Act
        var offenders = domain.SelectMany(ForbiddenTypes);

        // Assert
        domain.Should().Contain(typeof(Document));
        offenders.Should().BeEmpty();
    }

    [Fact]
    public void ForbiddenTypes_ADomainTypeHoldingAQuery_IsFound()
    {
        // Act
        var found = ForbiddenTypes(typeof(HoldingAQuery));

        // Assert
        found.Should().NotBeEmpty();
    }

    [Theory]
    [InlineData(typeof(HoldingAPermission))]
    [InlineData(typeof(TakingAPermissionInTheConstructor))]
    public void ForbiddenTypes_ADomainTypeUsingItsOwnAuthorization_IsFound(Type type)
    {
        // Act
        var found = ForbiddenTypes(type);

        // Assert
        found.Should().Contain(typeof(ApproveDocuments));
    }

    private static IEnumerable<Type> QueryHandlers() => Module.GetTypes().Where(type =>
        !type.IsAbstract && type.GetInterfaces().Any(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IQueryHandler<,>)));

    private const BindingFlags Declared = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static
                                          | BindingFlags.DeclaredOnly;

    private static bool TakesServiceProvider(Type type) => type.GetConstructors(Declared).Cast<MethodBase>()
        .Concat(type.GetMethods(Declared))
        .SelectMany(method => method.GetParameters())
        .Any(parameter => parameter.ParameterType == typeof(IServiceProvider));

    private static bool IsMisplacedAuthorizationType(Type type) =>
        (typeof(IPermissionDefinition).IsAssignableFrom(type) || typeof(IScopeBindingProvider).IsAssignableFrom(type))
        && type.Namespace?.EndsWith(".Authorization", StringComparison.Ordinal) != true;

    private static IEnumerable<Type> ForbiddenTypes(Type type)
    {
        var members = type.GetMethods(Declared).SelectMany(method => method.GetParameters()
                .Where(parameter => !IsAllowedAggregateParameter(type, parameter.ParameterType))
                .Select(parameter => parameter.ParameterType)
                .Append(method.ReturnType))
            .Concat(type.GetConstructors(Declared).SelectMany(constructor => constructor.GetParameters())
                .Select(parameter => parameter.ParameterType))
            .Concat(type.GetProperties(Declared).Select(property => property.PropertyType))
            .Concat(type.GetFields(Declared).Select(field => field.FieldType))
            .Concat(type.GetInterfaces())
            .Append(type.BaseType ?? typeof(object));

        return members.SelectMany(Unwrapped).Where(IsTechnical);
    }

    private static bool IsAllowedAggregateParameter(Type owner, Type parameter) =>
        typeof(IAggregateRoot<Guid>).IsAssignableFrom(owner)
        && (parameter == typeof(ICurrentIdentity) || typeof(DocumentCommand).IsAssignableFrom(parameter));

    private static IEnumerable<Type> Unwrapped(Type type) =>
        type.IsGenericType ? type.GetGenericArguments().SelectMany(Unwrapped).Append(type) : [type];

    // NEvo.Ddd and NEvo.Ddd.EventSourcing are the building blocks of a domain; these are not. Of the example a domain knows
    // its own Domain only.
    private static bool IsTechnical(Type type) =>
        new[] { "NEvo.Messaging", "NEvo.Authorization", "NEvo.EntityFramework", "NEvo.Audit", "Microsoft.EntityFrameworkCore" }
            .Any(prefix => type.Namespace?.StartsWith(prefix, StringComparison.Ordinal) == true)
        || (type.Namespace?.StartsWith("NEvo.EventSourcingExample", StringComparison.Ordinal) == true
            && type.Namespace != typeof(Document).Namespace);

    private sealed class TakingTheProvider(IServiceProvider services)
    {
        public IServiceProvider Services { get; } = services;
    }

    private sealed class MisplacedPermission : IPermissionDefinition
    {
        public static PermissionDescriptor Descriptor { get; } = Permission.Define("test.misplaced", "Test");
    }

    private sealed class HoldingAPermission
    {
        public ApproveDocuments? Permission { get; set; }
    }

    private sealed class TakingAPermissionInTheConstructor(ApproveDocuments permission)
    {
        public override string ToString() => permission.ToString()!;
    }

    private sealed class HoldingAQuery
    {
        public GetDocumentQuery? Query { get; set; }
    }
}
