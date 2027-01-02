using System.Data.Common;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using NEvo.Audit;
using NEvo.Booking.Availability;
using NEvo.Booking.Availability.Persistence;
using NEvo.Booking.Hosting;
using NEvo.Booking.Reservations.Persistence;
using NEvo.Booking.RoomManagement.Persistence;
using NEvo.Booking.Tests.Scenarios;
using NEvo.Iam.Tests;

namespace NEvo.Booking.Tests.Monolith;

/// <summary>SQLite neither runs the migrations nor lets two writers overlap.</summary>
public sealed class MonolithSqlServerTests
{
    [SqlServerFact]
    [Trait("Category", "SqlServer")]
    public async Task Host_OnSqlServer_MigratesEveryContextAndWorks()
    {
        // Arrange
        await using var database = await SqlServerDatabase.CreateAsync();
        await using var system = new MonolithSystem(Users.All, database.ConnectionString);
        var manager = system.ClientOf(Users.ManagerOfA);

        // Act
        var roomId = await manager.RegisteredAsync(Hotels.A, "101");
        await (await manager.ChangeAsync(roomId, "Suite")).ShouldBeOkAsync();

        // Assert
        (await manager.RoomsAsync()).Items.Should().ContainSingle().Which.Name.Should().Be("Suite");
        (await system.RoomManagementAuditAsync()).Should().OnlyContain(r => r.Outcome == AuditOutcome.Succeeded).And.HaveCount(2);
        await using var scope = system.Services.CreateAsyncScope();
        foreach (var context in new DbContext[]
                 {
                     scope.ServiceProvider.GetRequiredService<RoomManagementDbContext>(),
                     scope.ServiceProvider.GetRequiredService<AvailabilityDbContext>(),
                     scope.ServiceProvider.GetRequiredService<ReservationsDbContext>(),
                     scope.ServiceProvider.GetRequiredService<OperationsDbContext>(),
                     scope.ServiceProvider.GetRequiredService<AuditDbContext>()
                 })
        {
            context.Database.HasPendingModelChanges().Should().BeFalse($"{context.GetType().Name} has a migration for its model");
            (await context.Database.GetPendingMigrationsAsync()).Should().BeEmpty();
            (await context.Database.GetAppliedMigrationsAsync()).Should()
                .HaveCount(context switch
                {
                    RoomManagementDbContext => 4,
                    ReservationsDbContext => 4,
                    _ => 1
                }, "each context has a history of its own");
        }
    }

    [SqlServerFact]
    [Trait("Category", "SqlServer")]
    public async Task ChangeRoom_OverlappingADeactivation_IsRefused()
    {
        // Arrange
        await using var database = await SqlServerDatabase.CreateAsync();
        var overlap = new BeforeFirstChangeOfARoom();
        await using var system = new MonolithSystem(Users.All, database.ConnectionString, interceptors: overlap);
        var manager = system.ClientOf(Users.ManagerOfA);
        var roomId = await manager.RegisteredAsync(Hotels.A, "101");

        // The change has read the active room and is about to save: now the room is deactivated.
        overlap.Run = async () => await (await system.ClientOf(Users.ManagerOfA).DeactivateAsync(roomId)).ShouldBeOkAsync();

        // Act
        var change = await manager.ChangeAsync(roomId, "Suite");

        // Assert
        await change.ShouldBeRefusedAsync("concurrency-conflict");
        (await manager.RoomsAsync()).Items.Should().ContainSingle()
            .Which.Should().BeEquivalentTo(new RoomView(roomId, Hotels.A, "101", 2, "Inactive"), o => o.Excluding(r => r.Version));
        (await system.RoomManagementAuditAsync()).Where(r => r.Operation == "rooms.change")
            .Should().ContainSingle().Which.Outcome.Should().Be(AuditOutcome.Failed);
    }

    private sealed class BeforeFirstChangeOfARoom : SaveChangesInterceptor
    {
        public Func<Task>? Run { get; set; }

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            var changesARoom = eventData.Context is RoomManagementDbContext rooms
                && rooms.ChangeTracker.Entries().Any(e => e.State == EntityState.Modified);
            if (changesARoom && Run is { } run)
            {
                Run = null;   // the other operation saves through this interceptor too
                await run();
            }

            return result;
        }
    }
}
