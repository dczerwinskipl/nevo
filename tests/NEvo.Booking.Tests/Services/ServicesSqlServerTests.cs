using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NEvo.Booking.Availability;
using NEvo.Booking.Availability.Persistence;
using NEvo.Booking.Hosting;
using NEvo.Booking.Reservations.Persistence;
using NEvo.Booking.RoomManagement.Persistence;
using NEvo.Booking.ServiceHosting;
using NEvo.Booking.Tests.Scenarios;
using NEvo.Iam.Tests;

namespace NEvo.Booking.Tests.Services;

/// <summary>SQLite does not run the migrations.</summary>
public sealed class ServicesSqlServerTests
{
    [SqlServerFact]
    [Trait("Category", "SqlServer")]
    public async Task Services_OnSqlServer_MigrateTheirDatabasesAndDeliverAnEvent()
    {
        // Arrange
        await using var rooms = await SqlServerDatabase.CreateAsync();
        await using var availability = await SqlServerDatabase.CreateAsync();
        await using var reservations = await SqlServerDatabase.CreateAsync();
        await using var system = await ServicesSystem.StartAsync(new(Users.All)
        {
            SqlServerForReservations = reservations.ConnectionString,
            SqlServerForRooms = rooms.ConnectionString,
            SqlServerForAvailability = availability.ConnectionString
        });
        var manager = system.RoomManagement(Users.ManagerOfA);
        var days = new Days(10, 15);

        // Act & Assert
        var roomId = await manager.RegisteredAsync(Hotels.A, "101");
        await Eventually.HoldsAsync(async () =>
            (await system.Availability(Users.ManagerOfA).FreeRoomsAsync(days)).Should().Equal(roomId));
        await (await manager.DeactivateAsync(roomId)).ShouldBeOkAsync();
        await Eventually.HoldsAsync(async () =>
            (await system.Availability(Users.ManagerOfA).FreeRoomsAsync(days)).Should().BeEmpty());

        await ShouldBeMigratedAsync(system.ReservationsHost.Services, typeof(ReservationsDbContext), audited: false, hasOperations: true);
        await ShouldBeMigratedAsync(system.Rooms.Services, typeof(RoomManagementDbContext), hasOperations: true);
        await ShouldBeMigratedAsync(system.AvailabilityHost.Services, typeof(AvailabilityDbContext));
    }

    [SqlServerFact]
    [Trait("Category", "SqlServer")]
    public async Task Reserve_TwoSimultaneous_ExactlyOneIsConfirmed()
    {
        // Arrange
        await using var rooms = await SqlServerDatabase.CreateAsync(readCommittedSnapshot: true);
        await using var availability = await SqlServerDatabase.CreateAsync(readCommittedSnapshot: true);
        await using var reservations = await SqlServerDatabase.CreateAsync(readCommittedSnapshot: true);
        var together = new AllSaveTogether();
        await using var system = await ServicesSystem.StartAsync(new(Users.All)
        {
            SqlServerForRooms = rooms.ConnectionString,
            SqlServerForAvailability = availability.ConnectionString,
            SqlServerForReservations = reservations.ConnectionString,
            Configure = (_, settings) => settings.Interceptors = [.. settings.Interceptors, together]
        });

        // Act & Assert
        await SimultaneousReservationScenarios.ExactlyOneIsConfirmedAsync(system, together);
    }

    [SqlServerFact]
    [Trait("Category", "SqlServer")]
    public async Task Reserve_TwoSimultaneousForSeparateDays_BothAreReserved()
    {
        // Arrange
        await using var rooms = await SqlServerDatabase.CreateAsync(readCommittedSnapshot: true);
        await using var availability = await SqlServerDatabase.CreateAsync(readCommittedSnapshot: true);
        await using var reservations = await SqlServerDatabase.CreateAsync(readCommittedSnapshot: true);
        var together = new AllSaveTogether();
        await using var system = await ServicesSystem.StartAsync(new(Users.All)
        {
            SqlServerForRooms = rooms.ConnectionString,
            SqlServerForAvailability = availability.ConnectionString,
            SqlServerForReservations = reservations.ConnectionString,
            Configure = (_, settings) => settings.Interceptors = [.. settings.Interceptors, together]
        });

        // Act & Assert
        await SimultaneousReservationScenarios.IndependentDaysAreBothReservedAsync(system, together);
    }

    [SqlServerFact]
    [Trait("Category", "SqlServer")]
    public async Task Maintenance_TwoSimultaneousChanges_OneWinsAndOtherGetsRealRefusal()
    {
        // Arrange
        await using var rooms = await SqlServerDatabase.CreateAsync(readCommittedSnapshot: true);
        await using var availability = await SqlServerDatabase.CreateAsync(readCommittedSnapshot: true);
        var together = new AllSaveTogether();
        await using var system = await ServicesSystem.StartAsync(new(Users.All)
        {
            SqlServerForRooms = rooms.ConnectionString,
            SqlServerForAvailability = availability.ConnectionString,
            Configure = (_, settings) => settings.Interceptors = [.. settings.Interceptors, together]
        });

        // Act & Assert
        await SimultaneousMaintenanceScenarios.TwoChangesAtOnce_OneWinsAndOtherGetsRealRefusalAsync(system, together);
    }

    [SqlServerTheory]
    [Trait("Category", "SqlServer")]
    [InlineData("withdraw")]
    [InlineData("change")]
    [InlineData("cancel")]
    public async Task Confirm_SlowWithAnotherOperation_RefusesTheOtherAndKeepsTheClaim(string secondOperation)
    {
        // Arrange
        // Row versions are what a database that EF creates has, so a reader does not wait for a writer.
        await using var rooms = await SqlServerDatabase.CreateAsync(readCommittedSnapshot: true);
        await using var availability = await SqlServerDatabase.CreateAsync(readCommittedSnapshot: true);
        await using var reservations = await SqlServerDatabase.CreateAsync(readCommittedSnapshot: true);
        await using var system = await ServicesSystem.StartAsync(new(Users.All)
        {
            SqlServerForRooms = rooms.ConnectionString,
            SqlServerForAvailability = availability.ConnectionString,
            SqlServerForReservations = reservations.ConnectionString
        });

        // Act & Assert
        await OverlappingReservationScenarios.DuringASlowConfirmationAsync(system, secondOperation);
    }

    [SqlServerTheory]
    [Trait("Category", "SqlServer")]
    [InlineData("deactivate")]
    [InlineData("cancel")]
    [InlineData("withdraw")]
    [InlineData("confirm")]
    public async Task Operation_WhoseEventLosesARace_SucceedsAndTheEventArrives(string operation)
    {
        // Arrange
        // Only Availability has two writers here.
        await using var availability = await SqlServerDatabase.CreateAsync(readCommittedSnapshot: true);
        await using var system = await ServicesSystem.StartAsync(new(Users.All) { SqlServerForAvailability = availability.ConnectionString });
        var race = await EventRaceScenario.PrepareAsync(system, operation);

        // Act
        await (await race.RunAsync()).ShouldBeOkAsync();

        // Assert
        await Eventually.HoldsAsync(race.ShouldBeDoneAsync);
    }

    private static async Task ShouldBeMigratedAsync(IServiceProvider services, Type module, bool audited = true, bool hasOperations = false)
    {
        await using var scope = services.CreateAsyncScope();
        var types = new List<Type> { module, typeof(MessagingDbContext) };
        if (audited)
            types.Add(typeof(AuditDbContext));
        if (hasOperations)
            types.Add(typeof(OperationsDbContext));

        foreach (var type in types)
        {
            var context = (DbContext)scope.ServiceProvider.GetRequiredService(type);
            context.Database.HasPendingModelChanges().Should().BeFalse($"{type.Name} has a migration for its model");
            (await context.Database.GetPendingMigrationsAsync()).Should().BeEmpty();
            (await context.Database.GetAppliedMigrationsAsync()).Should()
                .HaveCount(type == typeof(RoomManagementDbContext) ? 4 : type == typeof(ReservationsDbContext) ? 4 : 1,
                    "each context has a history of its own");
        }
    }
}
