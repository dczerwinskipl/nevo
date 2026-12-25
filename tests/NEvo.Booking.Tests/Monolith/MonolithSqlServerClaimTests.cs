using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using NEvo.Audit;
using NEvo.Booking.Availability;
using NEvo.Booking.Availability.Contracts;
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
    public async Task OfSimultaneousHolds_ForOverlappingDays_ExactlyOneWins_InEveryRound()
    {
        await using var database = await SqlServerDatabase.CreateAsync(readCommittedSnapshot: true);
        await using var system = new MonolithSystem(Users.All, database.ConnectionString);
        var manager = system.ClientOf(Users.ManagerOfA);

        for (var round = 0; round < Rounds; round++)
        {
            var room = await manager.RegisteredAsync(Hotels.A, $"{round}");

            var results = await Task.WhenAll(Enumerable.Range(0, Writers)
                .Select(i => Task.Run(() => system.SendAsync(AHold(room, new(10 + i, 15 + i))))));

            results.Should().ContainSingle(r => r == "ok", $"round {round}: {string.Join(", ", results)}");
            results.Where(r => r != "ok").Should()
                .OnlyContain(r => r == "room.changed-meanwhile" || r == "room.not-available", $"round {round}");
        }
    }

    [SqlServerFact]
    [Trait("Category", "SqlServer")]
    public async Task HoldsThatReadTheSameState_LoseAsChangedMeanwhile_AlsoForDaysThatAreStillFree()
    {
        await using var database = await SqlServerDatabase.CreateAsync(readCommittedSnapshot: true);
        var together = new AllSaveTogether();
        await using var system = new MonolithSystem(Users.All, database.ConnectionString, interceptors: together);
        var manager = system.ClientOf(Users.ManagerOfA);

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

            results.Should().ContainSingle(r => r == "ok", $"round {round}: {string.Join(", ", results)}");
            results.Where(r => r != "ok").Should().OnlyContain(r => r == "room.changed-meanwhile", $"round {round}");

            // A refused one for other days succeeds when it is repeated.
            foreach (var hold in holds.Where((_, i) => results[i] != "ok"))
            {
                (await system.SendAsync(hold)).Should().Be(overlapping ? "room.not-available" : "ok", $"round {round}");
            }
        }
    }

    [SqlServerFact]
    [Trait("Category", "SqlServer")]
    public async Task AConfirmation_ThatOverlapsAnotherClaim_IsRefused_AndSucceedsWhenRepeated()
    {
        await using var database = await SqlServerDatabase.CreateAsync(readCommittedSnapshot: true);
        var overlap = new BeforeTheNextSave();
        await using var system = new MonolithSystem(Users.All, database.ConnectionString, interceptors: overlap);
        var room = await system.ClientOf(Users.ManagerOfA).RegisteredAsync(Hotels.A, "101");
        var hold = AHold(room, new(10, 15));
        (await system.SendAsync(hold)).Should().Be("ok");

        overlap.Run = async () => (await system.SendAsync(AHold(room, new(20, 25)))).Should().Be("ok");
        var confirm = new ConfirmClaim(hold.HoldId);

        (await system.SendAsync(confirm)).Should().Be("room.changed-meanwhile");
        (await system.SendAsync(confirm)).Should().Be("ok");
    }

    [SqlServerFact]
    [Trait("Category", "SqlServer")]
    public async Task Maintenance_ThatLosesToAHold_IsRefused_AndNothingIsStored()
    {
        await using var database = await SqlServerDatabase.CreateAsync(readCommittedSnapshot: true);
        var overlap = new BeforeTheNextSave();
        await using var system = new MonolithSystem(Users.All, database.ConnectionString, interceptors: overlap);
        var room = await system.ClientOf(Users.ManagerOfA).RegisteredAsync(Hotels.A, "101");
        var planner = system.ClientOf(Users.PlannerOfA);

        overlap.Run = async () => (await system.SendAsync(AHold(room, new(10, 15)))).Should().Be("ok");
        var plan = await planner.PlanAsync(Guid.NewGuid(), room, new(10, 15));

        await plan.ShouldBeRefusedAsync("room.changed-meanwhile");
        (await planner.FreeRoomsAsync(new(10, 15))).Should().BeEmpty("the hold has the days");
        (await system.AvailabilityAuditAsync()).Where(r => r.Operation == "maintenance.plan")
            .Should().ContainSingle().Which.Outcome.Should().Be(AuditOutcome.Failed);
    }

    private static bool ChangesARoomOfAvailability(DbContextEventData eventData) =>
        eventData.Context is AvailabilityDbContext db && db.ChangeTracker.Entries().Any(e => e.State == EntityState.Modified);

    /// <summary>Holds every writer at its save until all have read the room.</summary>
    private sealed class AllSaveTogether : SaveChangesInterceptor
    {
        private TaskCompletionSource _all = new();
        private int _missing;

        public void Expect(int writers)
        {
            _all = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _missing = writers;
        }

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            var all = _all;
            if (ChangesARoomOfAvailability(eventData) && Volatile.Read(ref _missing) > 0)
            {
                if (Interlocked.Decrement(ref _missing) == 0)
                {
                    all.SetResult();
                }

                await all.Task.WaitAsync(TimeSpan.FromSeconds(20), cancellationToken);
            }

            return result;
        }
    }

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
