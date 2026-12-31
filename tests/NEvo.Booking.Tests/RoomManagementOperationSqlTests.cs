using System.Data.Common;
using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using NEvo.Booking.RoomManagement;
using NEvo.Booking.Tests.Monolith;
using NEvo.Booking.Tests.Scenarios;
using NEvo.Booking.Tests.Services;
using NEvo.Iam.Tests;

namespace NEvo.Booking.Tests;

public sealed class RoomManagementOperationSqlTests
{
    [SqlServerTheory]
    [Trait("Category", "SqlServer")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RoomOperations_OnTwoHosts_SurviveDuplicateRequestsAndKilledTransactions(bool split)
    {
        await using var database = await SqlServerDatabase.CreateAsync(readCommittedSnapshot: true);
        var probe = new KillConnection(database.ConnectionString);
        if (split)
        {
            await using var system = await ServicesSystem.StartAsync(new(Users.All)
            {
                SqlServerForRooms = database.ConnectionString,
                Configure = (rooms, _) => rooms.Interceptors = [probe]
            });
            await using var other = system.AnotherRoomsHost();
            await ExerciseRoomsAsync(system.RoomManagement(Users.ManagerOfA), other.Client(system.Token(Module.RoomManagement, Users.ManagerOfA)), probe);
            await ExerciseHotelsAsync(system.RoomManagement(Users.ManagerOfA), other.Client(system.Token(Module.RoomManagement, Users.ManagerOfA)), probe);
        }
        else
        {
            await using var system = new MonolithSystem(Users.All, database.ConnectionString, null, probe);
            await using var other = new MonolithSystem(Users.All, database.ConnectionString);
            await ExerciseRoomsAsync(system.RoomManagement(Users.ManagerOfA), other.RoomManagement(Users.ManagerOfA), probe);
            await ExerciseHotelsAsync(system.RoomManagement(Users.ManagerOfA), other.RoomManagement(Users.ManagerOfA), probe);
        }
    }

    [SqlServerTheory]
    [Trait("Category", "SqlServer")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SimultaneousWrites_DifferentOperationsOnSameRoomAndHotel_ExactlyOneWins(bool split)
    {
        await using var database = await SqlServerDatabase.CreateAsync(readCommittedSnapshot: true);
        var barrier = new RoomSaveBarrier();
        if (split)
        {
            await using var system = await ServicesSystem.StartAsync(new(Users.All)
            {
                SqlServerForRooms = database.ConnectionString,
                Configure = (rooms, _) => rooms.Interceptors = [barrier]
            });
            await AssertSimultaneousAsync(system.RoomManagement(Users.ManagerOfA), barrier);
        }
        else
        {
            await using var system = new MonolithSystem(Users.All, database.ConnectionString, null, barrier);
            await AssertSimultaneousAsync(system.RoomManagement(Users.ManagerOfA), barrier);
        }
    }

    private static async Task AssertSimultaneousAsync(HttpClient manager, RoomSaveBarrier barrier)
    {
        // Simultaneous room changes
        var roomId = await manager.RegisteredAsync(Hotels.A, "101");
        var roomVersion = (await manager.RoomsAsync()).Items.Single(r => r.RoomId == roomId).Version;
        barrier.Expect(2);
        var roomResponses = await Task.WhenAll(
            manager.PostAsJsonAsync("/api/room-management/rooms/change",
                new { roomId, name = "A", capacity = 3, operationId = Guid.CreateVersion7(), version = roomVersion }),
            manager.PostAsJsonAsync("/api/room-management/rooms/change",
                new { roomId, name = "B", capacity = 4, operationId = Guid.CreateVersion7(), version = roomVersion }));
        roomResponses.Select(r => r.StatusCode).Should().BeEquivalentTo([HttpStatusCode.OK, HttpStatusCode.Conflict]);
        await roomResponses.Single(r => r.StatusCode == HttpStatusCode.Conflict).ShouldBeRefusedAsync("concurrency-conflict");

        // Simultaneous hotel renames
        await (await manager.AddHotelAsync(Hotels.A, "Hotel A")).ShouldBeOkAsync();
        var hotelVersion = (await manager.HotelsAsync()).Items.Single(h => h.HotelId == Hotels.A).Version;
        barrier.Expect(2);
        var hotelResponses = await Task.WhenAll(
            manager.PostAsJsonAsync("/api/room-management/hotels/rename",
                new { hotelId = Hotels.A, name = "One", operationId = Guid.CreateVersion7(), version = hotelVersion }),
            manager.PostAsJsonAsync("/api/room-management/hotels/rename",
                new { hotelId = Hotels.A, name = "Two", operationId = Guid.CreateVersion7(), version = hotelVersion }));
        hotelResponses.Select(r => r.StatusCode).Should().BeEquivalentTo([HttpStatusCode.OK, HttpStatusCode.Conflict]);
        await hotelResponses.Single(r => r.StatusCode == HttpStatusCode.Conflict).ShouldBeRefusedAsync("concurrency-conflict");
    }

    private static async Task ExerciseRoomsAsync(HttpClient first, HttpClient other, KillConnection probe)
    {
        foreach (var killAt in new[] { 0, 1, 2 })
        {
            var roomId = Guid.NewGuid();
            string? version = null;
            foreach (var path in new[] { "", "/change", "/deactivate" })
            {
                var body = new { roomId, hotelId = Hotels.A, name = $"R{killAt}{path}", capacity = 2, version, operationId = Guid.CreateVersion7() };
                Task<HttpResponseMessage> Send(HttpClient client) => client.PostAsJsonAsync("/api/room-management/rooms" + path, body);

                probe.Countdown = killAt;
                if (killAt > 0)
                {
                    var lost = await Send(first);
                    ((int)lost.StatusCode).Should().BeGreaterThanOrEqualTo(500);
                    probe.Countdown.Should().Be(0);
                }

                var responses = await Task.WhenAll(Send(other), Send(first));
                foreach (var response in responses)
                    await response.ShouldBeOkAsync();
                var answers = await Task.WhenAll(responses.Select(x => x.Content.ReadFromJsonAsync<Answer>()));
                answers.Select(x => x!.Replayed).Should().BeEquivalentTo([false, true]);
                version = (await first.RoomsAsync()).Items.Single(r => r.RoomId == roomId).Version;
                answers.Should().OnlyContain(x => x!.Version == version);
            }
        }
    }

    private static async Task ExerciseHotelsAsync(HttpClient first, HttpClient other, KillConnection probe)
    {
        foreach (var killAt in new[] { 0, 1, 2 })
        {
            string? version = null;
            foreach (var path in new[] { "", "/rename", "/delete" })
            {
                var body = new { hotelId = Hotels.A, name = $"H{killAt}{path}", version, operationId = Guid.CreateVersion7() };
                Task<HttpResponseMessage> Send(HttpClient client) => client.PostAsJsonAsync("/api/room-management/hotels" + path, body);

                probe.Countdown = killAt;
                if (killAt > 0)
                {
                    var lost = await Send(first);
                    ((int)lost.StatusCode).Should().BeGreaterThanOrEqualTo(500);
                    probe.Countdown.Should().Be(0);
                }

                var responses = await Task.WhenAll(Send(other), Send(first));
                foreach (var response in responses)
                    await response.ShouldBeOkAsync();
                var answers = await Task.WhenAll(responses.Select(x => x.Content.ReadFromJsonAsync<Answer>()));
                answers.Select(x => x!.Replayed).Should().BeEquivalentTo([false, true]);
                if (path == "/delete")
                {
                    answers.Should().OnlyContain(x => x!.Version == null);
                }
                else
                {
                    version = (await first.HotelsAsync()).Items.Single(h => h.HotelId == Hotels.A).Version;
                    answers.Should().OnlyContain(x => x!.Version == version);
                }
            }
        }
    }

    private sealed record Answer(bool Replayed, string? Version);

    private sealed class RoomSaveBarrier : SaveChangesInterceptor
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
            var modifiesEntity = eventData.Context is RoomManagementDbContext db
                && db.ChangeTracker.Entries().Any(e => e.State == EntityState.Modified);
            if (modifiesEntity && Volatile.Read(ref _missing) > 0)
            {
                if (Interlocked.Decrement(ref _missing) == 0)
                    all.SetResult();
                await all.Task.WaitAsync(TimeSpan.FromSeconds(10), cancellationToken);
            }

            return result;
        }
    }

    // Cut the session after the row lock or after the Done update, before commit.
    private sealed class KillConnection(string connectionString) : DbCommandInterceptor
    {
        public int Countdown { get; set; }

        public override async ValueTask<int> NonQueryExecutedAsync(DbCommand command, CommandExecutedEventData eventData,
            int result, CancellationToken cancellationToken = default)
        {
            if (Countdown > 0 && eventData.Context is RoomManagementDbContext &&
                command.CommandText.Contains("UserOperations") && command.CommandText.Contains("UPDATE") && --Countdown == 0)
            {
                await using var killer = new SqlConnection(connectionString);
                await killer.OpenAsync(cancellationToken);
                await using var kill = killer.CreateCommand();
                kill.CommandText = $"KILL {((SqlConnection)command.Connection!).ServerProcessId}";
                await kill.ExecuteNonQueryAsync(cancellationToken);
            }
            return result;
        }
    }
}
