extern alias AvailabilityService;

using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using NEvo.Booking.Availability;
using NEvo.Booking.Availability.Domain;
using NEvo.Booking.Availability.Persistence;
using NEvo.Booking.Availability.UseCases;
using NEvo.Messaging.Ddd;
using NEvo.Messaging.Handling;
using CallAvailability = AvailabilityService::NEvo.Booking.Availability.Service.Authorization.CallAvailability;

namespace NEvo.Booking.Tests;

/// <summary>
/// Structural checks for Availability: S7 handler registration with a missing-handler control, AC43 no
/// <see cref="IServiceProvider"/> in module/API types, D-18 layout (authorization types in <c>*.Authorization</c>, including
/// <c>CallAvailability</c> in its service host, and a domain free of messaging/persistence/authorization), and no pending EF
/// model changes for SQL Server migrations.
/// </summary>
public sealed class AvailabilityArchitectureTests
{
    [Fact]
    public void AddAvailability_RegistersEveryHandlerInAssembly_WithMissingHandlerControl()
    {
        // Arrange
        var services = new ServiceCollection();
        services.AddAvailability();
        using var provider = services.BuildServiceProvider();
        var registered = provider.GetRequiredService<IOptions<MessageHandlerExtractorConfiguration>>().Value.Handlers;
        var assembly = typeof(AvailabilityModule).Assembly;
        // Availability handles its own domain events too, for the audit.
        var assemblyHandlers = ReservationsArchitectureTests.FindHandlers(assembly)
            .Union(assembly.GetTypes().Where(type => type.GetInterfaces().Any(
                i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IDomainEventHandler<>))))
            .ToList();

        // Act & Assert
        ReservationsArchitectureTests.MissingHandlers(assemblyHandlers, registered).Should().BeEmpty();

        // Control: omitting a real handler from the registered set is caught by the same check.
        var withoutOne = registered.Where(type => type != typeof(PlanMaintenanceHandler)).ToHashSet();
        ReservationsArchitectureTests.MissingHandlers(assemblyHandlers, withoutOne)
            .Should().ContainSingle().Which.Should().Be(typeof(PlanMaintenanceHandler));
    }

    [Fact]
    public void AvailabilityModuleAndApi_ConstructorsAndMethods_DoNotTakeIServiceProvider()
    {
        // Arrange
        var assemblies = new[] { typeof(AvailabilityModule).Assembly, typeof(AvailabilityEndpoints).Assembly };

        // Act
        var offenders = ReservationsArchitectureTests.FindServiceProviderParameters(assemblies.SelectMany(a => a.GetTypes()));

        // Assert
        offenders.Should().BeEmpty();
    }

    [Fact]
    public void AvailabilityAuthorizationTypes_StandInAuthorizationNamespace_WithFailingControl()
    {
        // Arrange
        var types = typeof(AvailabilityModule).Assembly.GetTypes()
            .Concat(typeof(CallAvailability).Assembly.GetTypes());

        // Act & Assert
        ReservationsArchitectureTests.MisplacedAuthorizationTypes(types).Should().BeEmpty();
        typeof(CallAvailability).Namespace.Should().EndWith(".Authorization");

        // Control: a type with a permission outside *.Authorization is caught.
        ReservationsArchitectureTests.MisplacedAuthorizationTypes([typeof(MisplacedAvailabilityPermission)]).Should().ContainSingle();
    }

    [Fact]
    public void AvailabilityDomain_ReferencedAssemblies_ExcludeMessagingPersistenceAndAuthorization()
    {
        // Arrange
        var referenced = typeof(Room).Assembly.GetReferencedAssemblies().Select(a => a.Name!).ToList();

        // Act & Assert
        ReservationsArchitectureTests.ForbiddenDomainReferences(referenced).Should().BeEmpty();
    }

    [Fact]
    public void SqlServerMigrations_ForAvailability_HaveNoPendingModelChanges()
    {
        // Arrange
        using var availability = new AvailabilityDbContext(new DbContextOptionsBuilder<AvailabilityDbContext>()
            .UseSqlServer("Server=unused;Database=unused", sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", AvailabilityDbContext.Schema))
            .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.CoreEventId.ManyServiceProvidersCreatedWarning))
            .Options);

        // Act & Assert
        availability.Database.HasPendingModelChanges().Should().BeFalse();
    }

    private sealed class MisplacedAvailabilityPermission : NEvo.Authorization.IPermissionDefinition
    {
        public static NEvo.Authorization.PermissionDescriptor Descriptor { get; } =
            NEvo.Authorization.Permission.Define("test.misplaced", "Test");
    }
}
