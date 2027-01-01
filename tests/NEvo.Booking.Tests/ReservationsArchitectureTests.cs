using System.Reflection;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using NEvo.Authorization;
using NEvo.Booking.Hosting;
using NEvo.Booking.Reservations;
using NEvo.Booking.Reservations.Domain;
using NEvo.Booking.Reservations.Persistence;
using NEvo.Booking.Reservations.UseCases;
using NEvo.Messaging.Cqrs.Commands;
using NEvo.Messaging.Cqrs.Queries;
using NEvo.Messaging.Events;
using NEvo.Messaging.Handling;

namespace NEvo.Booking.Tests;

/// <summary>
/// Structural checks for Reservations and the host operations store: S7 handler registration with a missing-handler control,
/// AC43 no <see cref="IServiceProvider"/> in module/API types, D-18 layout (authorization types in <c>*.Authorization</c> and
/// domain free of messaging/persistence/authorization), and no pending EF model changes for SQL Server migrations.
/// </summary>
public sealed class ReservationsArchitectureTests
{
    private static readonly Type[] HandlerInterfaces =
    [
        typeof(ICommandHandler<>),
        typeof(ICommandHandler<,>),
        typeof(IQueryHandler<,>),
        typeof(IEventHandler<>)
    ];

    [Fact]
    public void AddReservations_RegistersEveryHandlerInAssembly_WithMissingHandlerControl()
    {
        // Arrange
        var services = new ServiceCollection();
        services.AddReservations();
        using var provider = services.BuildServiceProvider();
        var registered = provider.GetRequiredService<IOptions<MessageHandlerExtractorConfiguration>>().Value.Handlers;
        var assemblyHandlers = FindHandlers(typeof(ReserveRoomHandler).Assembly);

        // Act & Assert
        MissingHandlers(assemblyHandlers, registered).Should().BeEmpty();

        // Control: omitting a real handler from the registered set is caught by the same check.
        var withoutOne = registered.Where(type => type != typeof(ReserveRoomHandler)).ToHashSet();
        MissingHandlers(assemblyHandlers, withoutOne).Should().ContainSingle().Which.Should().Be(typeof(ReserveRoomHandler));
    }

    [Fact]
    public void ReservationsModuleAndApi_ConstructorsAndMethods_DoNotTakeIServiceProvider()
    {
        // Arrange
        var assemblies = new[]
        {
            typeof(ReserveRoomHandler).Assembly,
            typeof(ReservationsEndpoints).Assembly
        };

        // Act
        var offenders = FindServiceProviderParameters(assemblies.SelectMany(a => a.GetTypes()));

        // Assert
        offenders.Should().BeEmpty();

        // Control: a type taking IServiceProvider is caught by the same check.
        FindServiceProviderParameters([typeof(MisplacedProviderConsumer)]).Should().ContainSingle();
    }

    [Fact]
    public void ReservationsAuthorizationTypes_StandInAuthorizationNamespace_WithFailingControl()
    {
        // Arrange
        var moduleTypes = typeof(ReservationsModule).Assembly.GetTypes();

        // Act & Assert
        MisplacedAuthorizationTypes(moduleTypes).Should().BeEmpty();

        // Control: a permission, scope, or binding outside *.Authorization is caught.
        MisplacedAuthorizationTypes([typeof(MisplacedPermission), typeof(MisplacedScope), typeof(MisplacedBinding)])
            .Should().HaveCount(3);
    }

    [Fact]
    public void ReservationsDomain_ReferencesNoMessagingPersistenceOrAuthorization_WithFailingControl()
    {
        // Arrange
        var referenced = typeof(Reservation).Assembly.GetReferencedAssemblies().Select(a => a.Name!).ToList();

        // Act & Assert
        ForbiddenDomainReferences(referenced).Should().BeEmpty();

        // Control: a reference to messaging, EF Core, or authorization is caught.
        ForbiddenDomainReferences(["NEvo.Ddd", "NEvo.Messaging", "Microsoft.EntityFrameworkCore", "NEvo.Authorization"])
            .Should().BeEquivalentTo(["NEvo.Messaging", "Microsoft.EntityFrameworkCore", "NEvo.Authorization"]);
    }

    [Fact]
    public void SqlServerMigrations_ForOperationsAndReservations_HaveNoPendingModelChanges()
    {
        // Arrange
        using var operations = new OperationsDbContext(new DbContextOptionsBuilder<OperationsDbContext>()
            .UseSqlServer("Server=unused;Database=unused", sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", OperationsDbContext.Schema))
            .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.CoreEventId.ManyServiceProvidersCreatedWarning))
            .Options);
        using var reservations = new ReservationsDbContext(new DbContextOptionsBuilder<ReservationsDbContext>()
            .UseSqlServer("Server=unused;Database=unused", sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", ReservationsDbContext.Schema))
            .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.CoreEventId.ManyServiceProvidersCreatedWarning))
            .Options);

        // Act & Assert
        operations.Database.HasPendingModelChanges().Should().BeFalse();
        reservations.Database.HasPendingModelChanges().Should().BeFalse();
    }

    internal static IReadOnlyList<Type> FindHandlers(Assembly assembly) =>
        assembly.GetTypes()
            .Where(type => type is { IsClass: true, IsAbstract: false }
                           && type.GetInterfaces().Any(iface => iface.IsGenericType
                                                                && HandlerInterfaces.Contains(iface.GetGenericTypeDefinition())))
            .ToList();

    internal static IReadOnlyList<Type> MissingHandlers(IReadOnlyList<Type> assemblyHandlers, IEnumerable<Type> registered)
    {
        var set = registered.ToHashSet();
        return assemblyHandlers.Where(type => !set.Contains(type)).ToList();
    }

    internal static IReadOnlyList<string> FindServiceProviderParameters(IEnumerable<Type> types) =>
        types
            .Where(type => type.Namespace is not "Microsoft.Extensions.DependencyInjection")
            .SelectMany(type => type.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
                .Cast<MethodBase>()
                .Concat(type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)))
            .Where(member => member.GetParameters().Any(p => p.ParameterType == typeof(IServiceProvider)))
            .Select(member => $"{member.DeclaringType?.FullName}.{member.Name}")
            .ToList();

    internal static IReadOnlyList<string> MisplacedAuthorizationTypes(IEnumerable<Type> types) =>
        types
            .Where(IsAuthorizationType)
            .Where(type => type.Namespace is null || !type.Namespace.EndsWith(".Authorization", StringComparison.Ordinal))
            .Select(type => type.FullName ?? type.Name)
            .ToList();

    internal static IReadOnlyList<string> ForbiddenDomainReferences(IEnumerable<string> assemblyNames) =>
        assemblyNames
            .Where(name => name.Contains("Messaging", StringComparison.OrdinalIgnoreCase)
                           || name.Contains("EntityFramework", StringComparison.OrdinalIgnoreCase)
                           || name.Contains("Authorization", StringComparison.OrdinalIgnoreCase)
                           || name.Contains("Audit", StringComparison.OrdinalIgnoreCase))
            .ToList();

    private static bool IsAuthorizationType(Type type) =>
        typeof(IPermissionDefinition).IsAssignableFrom(type)
        || typeof(IScopeBindingProvider).IsAssignableFrom(type)
        || type.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
            .Any(f => f.FieldType.IsGenericType && f.FieldType.GetGenericTypeDefinition() == typeof(ScopeDimension<>));

    private sealed class MisplacedProviderConsumer(IServiceProvider services)
    {
        public IServiceProvider Services { get; } = services;
    }

    private sealed class MisplacedPermission : IPermissionDefinition
    {
        public static PermissionDescriptor Descriptor { get; } = Permission.Define("test.misplaced", "Test");
    }

    private static class MisplacedScope
    {
        public static readonly ScopeDimension<Guid> Thing = new("thing");
    }

    private sealed class MisplacedBinding : IScopeBindingProvider
    {
        public void Configure(ScopeBindingBuilder bindings) { }
    }
}
