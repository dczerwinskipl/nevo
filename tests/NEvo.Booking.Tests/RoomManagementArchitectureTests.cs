extern alias RoomManagementService;

using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using NEvo.Booking.RoomManagement;
using NEvo.Booking.RoomManagement.Domain;
using NEvo.Booking.RoomManagement.Persistence;
using NEvo.Booking.RoomManagement.UseCases;
using NEvo.Messaging.Handling;
using CallRoomManagement = RoomManagementService::NEvo.Booking.RoomManagement.Service.Authorization.CallRoomManagement;

namespace NEvo.Booking.Tests;

/// <summary>
/// Structural checks for RoomManagement: S7 handler registration with a missing-handler control,
/// AC43 no <see cref="IServiceProvider"/> in module/API types, D-18 layout (authorization types in <c>*.Authorization</c>
/// including <c>CallRoomManagement</c> in its service host, and domain free of messaging/persistence/authorization),
/// and no pending EF model changes for SQL Server migrations.
/// </summary>
public sealed class RoomManagementArchitectureTests
{
    [Fact]
    public void AddRoomManagement_RegistersEveryHandlerInAssembly_WithMissingHandlerControl()
    {
        // Arrange
        var services = new ServiceCollection();
        services.AddRoomManagement();
        using var provider = services.BuildServiceProvider();
        var registered = provider.GetRequiredService<IOptions<MessageHandlerExtractorConfiguration>>().Value.Handlers;
        var assemblyHandlers = ReservationsArchitectureTests.FindHandlers(typeof(RegisterRoomHandler).Assembly);

        // Act & Assert
        ReservationsArchitectureTests.MissingHandlers(assemblyHandlers, registered).Should().BeEmpty();

        // Control: omitting a real handler from the registered set is caught by the same check.
        var withoutOne = registered.Where(type => type != typeof(RenameHotelHandler)).ToHashSet();
        ReservationsArchitectureTests.MissingHandlers(assemblyHandlers, withoutOne)
            .Should().ContainSingle().Which.Should().Be(typeof(RenameHotelHandler));
    }

    [Fact]
    public void RoomManagementModuleAndApi_ConstructorsAndMethods_DoNotTakeIServiceProvider()
    {
        // Arrange
        var assemblies = new[]
        {
            typeof(RegisterRoomHandler).Assembly,
            typeof(RoomManagementEndpoints).Assembly
        };

        // Act
        var offenders = ReservationsArchitectureTests.FindServiceProviderParameters(assemblies.SelectMany(a => a.GetTypes()));

        // Assert
        offenders.Should().BeEmpty();
    }

    [Fact]
    public void RoomManagementAuthorizationTypes_StandInAuthorizationNamespace_WithFailingControl()
    {
        // Arrange
        var types = typeof(RoomManagementModule).Assembly.GetTypes()
            .Concat(typeof(CallRoomManagement).Assembly.GetTypes());

        // Act & Assert
        ReservationsArchitectureTests.MisplacedAuthorizationTypes(types).Should().BeEmpty();
        typeof(CallRoomManagement).Namespace.Should().EndWith(".Authorization");
    }

    [Fact]
    public void RoomManagementDomain_ReferencedAssemblies_ExcludeMessagingPersistenceAndAuthorization()
    {
        // Arrange
        var referenced = typeof(Room).Assembly.GetReferencedAssemblies().Select(a => a.Name!).ToList();

        // Act & Assert
        ReservationsArchitectureTests.ForbiddenDomainReferences(referenced).Should().BeEmpty();
    }

    [Fact]
    public void SqlServerMigrations_ForRoomManagement_HaveNoPendingModelChanges()
    {
        // Arrange
        using var roomManagement = new RoomManagementDbContext(new DbContextOptionsBuilder<RoomManagementDbContext>()
            .UseSqlServer("Server=unused;Database=unused", sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", RoomManagementDbContext.Schema))
            .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.CoreEventId.ManyServiceProvidersCreatedWarning))
            .Options);

        // Act & Assert
        roomManagement.Database.HasPendingModelChanges().Should().BeFalse();
    }
}
