using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using NEvo.Audit;
using NEvo.Booking.Availability;
using NEvo.Booking.Availability.Contracts;
using NEvo.Booking.Availability.Persistence;
using NEvo.Booking.Tests.Scenarios;
using NEvo.Iam.Tests;
using static NEvo.Booking.Tests.Monolith.ModuleMessages;

namespace NEvo.Booking.Tests.Monolith;

/// <summary>
/// Claims of one room that are made at the same time. SQLite does not let two writers overlap. The databases read row versions, as
/// one that EF creates does: without them a hold can end as a deadlock victim and not as a refusal.
/// </summary>
public sealed class MonolithSqlServerClaimTests
{
    private const int Rounds = 10;
    private const int Writers = 4;

    [SqlServerFact]
    [Trait("Category", "SqlServer")]
    public async Task Hold_SimultaneousForOverlappingDays_ExactlyOneWins()
    {
        // Arrange
        await using var database = await SqlServerDatabase.CreateAsync(readCommittedSnapshot: true);
        await using var system = new MonolithSystem(Users.All, database.ConnectionString);
        var manager = system.ClientOf(Users.ManagerOfA);

        // Act & Assert
        for (var round = 0; round < Rounds; round++)
        {
            var room = await manager.RegisteredAsync(Hotels.A, $"{round}");

            var results = await Task.WhenAll(Enumerable.Range(0, Writers)
                .Select(i => Task.Run(() => system.SendAsync(AHold(room, new(10 + i, 15 + i))))));

            results.Should().ContainSingle(r => r == "ok", $"round {round}: {string.Join(", ", results)}");
            results.Where(r => r != "ok").Should()
                .OnlyContain(r => r == "concurrency-conflict" || r == "room.not-available", $"round {round}");
        }
    }

    [SqlServerFact]
    [Trait("Category", "SqlServer")]
    public async Task Hold_SimultaneousReadsOfTheSameState_ResolveAfterHostRetries()
    {
        // Arrange
        await using var database = await SqlServerDatabase.CreateAsync(readCommittedSnapshot: true);
        var together = new AllSaveTogether();
        await using var system = new MonolithSystem(Users.All, database.ConnectionString, interceptors: together);
        var manager = system.ClientOf(Users.ManagerOfA);

        // Act & Assert
        for (var round = 0; round < Rounds; round++)
        {
            // Overlapping days in even rounds, different ones in odd rounds.
            var overlapping = round % 2 == 0;
            var room = await manager.RegisteredAsync(Hotels.A, $"{round}");
            var holds = Enumerable.Range(0, Writers)
                .Select(i => AHold(room, overlapping ? new(10, 15) : new(1 + 5 * i, 6 + 5 * i)))
                .ToList();

            together.Expect(Writers);
            var results = await Task.WhenAll(holds.Select(hold => Task.Run(() => system.SendAsync(hold))));

            if (overlapping)
            {
                results.Should().ContainSingle(r => r == "ok", $"round {round}: {string.Join(", ", results)}");
                results.Where(r => r != "ok").Should().OnlyContain(r => r == "room.not-available" || r == "concurrency-conflict", $"round {round}");
            }
            else
            {
                results.Should().OnlyContain(r => r == "ok", $"round {round}: {string.Join(", ", results)}");
            }
        }
    }

    [SqlServerFact]
    [Trait("Category", "SqlServer")]
    public async Task ConfirmClaim_OverlappingAnotherClaim_RetriesAndSucceeds()
    {
        // Arrange
        await using var database = await SqlServerDatabase.CreateAsync(readCommittedSnapshot: true);
        var overlap = new BeforeTheNextSave();
        await using var system = new MonolithSystem(Users.All, database.ConnectionString, interceptors: overlap);
        var room = await system.ClientOf(Users.ManagerOfA).RegisteredAsync(Hotels.A, "101");
        var hold = AHold(room, new(10, 15));
        (await system.SendAsync(hold)).Should().Be("ok");

        overlap.Run = async () => (await system.SendAsync(AHold(room, new(20, 25)))).Should().Be("ok");
        var confirm = new ConfirmClaim(hold.HoldId);

        // Act & Assert
        (await system.SendAsync(confirm)).Should().Be("ok");
    }

    [SqlServerFact]
    [Trait("Category", "SqlServer")]
    public async Task PlanMaintenance_LosingToAHold_RetriesAndRefusesAsNotAvailable()
    {
        // Arrange
        await using var database = await SqlServerDatabase.CreateAsync(readCommittedSnapshot: true);
        var overlap = new BeforeTheNextSave();
        await using var system = new MonolithSystem(Users.All, database.ConnectionString, interceptors: overlap);
        var room = await system.ClientOf(Users.ManagerOfA).RegisteredAsync(Hotels.A, "101");
        var planner = system.ClientOf(Users.PlannerOfA);

        overlap.Run = async () => (await system.SendAsync(AHold(room, new(10, 15)))).Should().Be("ok");

        // Act
        var plan = await planner.PlanAsync(Guid.NewGuid(), room, new(10, 15));

        // Assert
        await plan.ShouldBeRefusedAsync("room.not-available");
        (await planner.FreeRoomsAsync(new(10, 15))).Should().BeEmpty("the hold has the days");
        (await system.AvailabilityAuditAsync()).Where(r => r.Operation == "maintenance.plan")
            .Should().ContainSingle().Which.Outcome.Should().Be(AuditOutcome.Failed);
    }

    [SqlServerFact]
    [Trait("Category", "SqlServer")]
    public async Task Maintenance_TwoSimultaneousChanges_OneWinsAndOtherGetsRealRefusal()
    {
        // Arrange
        await using var database = await SqlServerDatabase.CreateAsync(readCommittedSnapshot: true);
        var together = new AllSaveTogether();
        await using var system = new MonolithSystem(Users.All, database.ConnectionString, interceptors: together);

        // Act & Assert
        await SimultaneousMaintenanceScenarios.TwoChangesAtOnce_OneWinsAndOtherGetsRealRefusalAsync(system, together);
    }

    private static bool ChangesARoomOfAvailability(DbContextEventData eventData) =>
        eventData.Context is AvailabilityDbContext db && db.ChangeTracker.Entries().Any(e => e.State == EntityState.Modified);

    /// <summary>Runs another operation after the first one has read the room and before it saves.</summary>
    private sealed class BeforeTheNextSave : SaveChangesInterceptor
    {
        public Func<Task>? Run { get; set; }

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (ChangesARoomOfAvailability(eventData) && Run is { } run)
            {
                Run = null;   // the other operation saves through this interceptor too
                Task other;
                using (ExecutionContext.SuppressFlow())
                {
                    other = Task.Run(run, CancellationToken.None); // on its own, not inside this operation
                }

                await other;
            }

            return result;
        }
    }
}
