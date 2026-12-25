using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NEvo.Booking.Availability;
using NEvo.Booking.Hosting;
using NEvo.Booking.RoomManagement;
using NEvo.Booking.ServiceHosting;
using NEvo.Booking.Tests.Scenarios;
using NEvo.Iam.Tests;

namespace NEvo.Booking.Tests.Services;

/// <summary>SQLite does not run the migrations.</summary>
public sealed class ServicesSqlServerTests
{
    [SqlServerFact]
    [Trait("Category", "SqlServer")]
    public async Task EachService_MigratesItsDatabase_AndAnEventGetsFromOneToTheOther()
    {
        await using var rooms = await SqlServerDatabase.CreateAsync();
        await using var availability = await SqlServerDatabase.CreateAsync();
        await using var system = await ServicesSystem.StartAsync(new(Users.All)
        {
            SqlServerForRooms = rooms.ConnectionString,
            SqlServerForAvailability = availability.ConnectionString
        });
        var manager = system.RoomManagement(Users.ManagerOfA);
        var days = new Days(10, 15);

        var roomId = await manager.RegisteredAsync(Hotels.A, "101");
        await Eventually.HoldsAsync(async () =>
            (await system.Availability(Users.ManagerOfA).FreeRoomsAsync(days)).Should().Equal(roomId));
        await (await manager.DeactivateAsync(roomId)).ShouldBeOkAsync();
        await Eventually.HoldsAsync(async () =>
            (await system.Availability(Users.ManagerOfA).FreeRoomsAsync(days)).Should().BeEmpty());

        await ShouldBeMigratedAsync(system.Rooms.Services, typeof(RoomManagementDbContext));
        await ShouldBeMigratedAsync(system.AvailabilityHost.Services, typeof(AvailabilityDbContext));
    }

    private static async Task ShouldBeMigratedAsync(IServiceProvider services, Type module)
    {
        await using var scope = services.CreateAsyncScope();
        foreach (var type in new[] { module, typeof(MessagingDbContext), typeof(AuditDbContext) })
        {
            var context = (DbContext)scope.ServiceProvider.GetRequiredService(type);
            context.Database.HasPendingModelChanges().Should().BeFalse($"{type.Name} has a migration for its model");
            (await context.Database.GetPendingMigrationsAsync()).Should().BeEmpty();
            (await context.Database.GetAppliedMigrationsAsync()).Should().ContainSingle("each context has a history of its own");
        }
    }
}
