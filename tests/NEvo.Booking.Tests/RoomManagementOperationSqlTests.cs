using System.Data.Common;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using FluentAssertions;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using NEvo.Booking.Hosting;
using NEvo.Booking.RoomManagement.Persistence;
using NEvo.Booking.Tests.Monolith;
using NEvo.Booking.Tests.Scenarios;
using NEvo.Booking.Tests.Services;
using NEvo.Iam.Tests;

namespace NEvo.Booking.Tests;

public sealed class RoomManagementOperationSqlTests
{
    private static readonly Guid EmptyHotel = Guid.Parse("55555555-5555-5555-5555-555555555555");
    private static readonly User ManagerOfAAndEmpty = new("manager-sql", "hotel-manager", Hotels.A, EmptyHotel);

    [SqlServerTheory]
    [Trait("Category", "SqlServer")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RoomOperations_OnTwoHosts_SurviveDuplicateRequestsAndKilledTransactions(bool split)
    {
        // Arrange
        await using var database = await SqlServerDatabase.CreateAsync(readCommittedSnapshot: true);
        var probe = new KillConnection(database.ConnectionString);
        User[] users = [.. Users.All, ManagerOfAAndEmpty];

        // Act & Assert
        if (split)
        {
            await using var system = await ServicesSystem.StartAsync(new(users)
            {
                SqlServerForRooms = database.ConnectionString,
                Configure = (rooms, _) => rooms.Interceptors = [probe]
            });
            await using var other = system.AnotherRoomsHost();
            var first = system.RoomManagement(ManagerOfAAndEmpty);
            var second = other.Client(system.Token(Module.RoomManagement, ManagerOfAAndEmpty));
            await ExerciseRoomsAsync(first, second, probe);
            await ExerciseHotelsAsync(first, second, EmptyHotel, probe);
        }
        else
        {
            await using var system = new MonolithSystem(users, database.ConnectionString, null, probe);
            await using var other = new MonolithSystem(users, database.ConnectionString);
            var first = system.RoomManagement(ManagerOfAAndEmpty);
            var second = other.RoomManagement(ManagerOfAAndEmpty);
            await ExerciseRoomsAsync(first, second, probe);
            await ExerciseHotelsAsync(first, second, EmptyHotel, probe);
        }
    }

    [SqlServerTheory]
    [Trait("Category", "SqlServer")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SimultaneousWrites_DifferentOperationsOnSameRoomAndHotel_ExactlyOneWins(bool split)
    {
        // Arrange
        await using var database = await SqlServerDatabase.CreateAsync(readCommittedSnapshot: true);
        var barrier = new RoomSaveBarrier();

        // Act & Assert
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

    [SqlServerTheory]
    [Trait("Category", "SqlServer")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SimultaneousCreates_DifferentOperationsWithSameId_OneWinsAndOtherRefusesAsAlreadyExists(bool split)
    {
        // Arrange
        await using var database = await SqlServerDatabase.CreateAsync(readCommittedSnapshot: true);
        if (split)
        {
            await using var system = await ServicesSystem.StartAsync(new(Users.All)
            {
                SqlServerForRooms = database.ConnectionString
            });
            await using var other = system.AnotherRoomsHost();
            await RaceSameCreateIdsAsync(
                system.RoomManagement(Users.ManagerOfA),
                other.Client(system.Token(Module.RoomManagement, Users.ManagerOfA)));
        }
        else
        {
            await using var system = new MonolithSystem(Users.All, database.ConnectionString);
            await using var other = new MonolithSystem(Users.All, database.ConnectionString);
            await RaceSameCreateIdsAsync(
                system.RoomManagement(Users.ManagerOfA),
                other.RoomManagement(Users.ManagerOfA));
        }
    }

    [SqlServerFact]
    [Trait("Category", "SqlServer")]
    public async Task RoomManagementDatabase_UpgradedFromUserOperations_MatchesEmptySchemaAndGuardsLostAnswersAcrossUpgrade()
    {
        // Arrange: create an upgraded database at the previous migration with an existing room, hotel, and old UserOperations rows.
        await using var upgraded = await SqlServerDatabase.CreateAsync(readCommittedSnapshot: true);
        await using var fresh = await SqlServerDatabase.CreateAsync(readCommittedSnapshot: true);

        var roomId = Guid.NewGuid();
        var seenRoomVersion = Guid.NewGuid();
        var currentRoomVersion = Guid.NewGuid();
        var seenHotelVersion = Guid.NewGuid();
        var currentHotelVersion = Guid.NewGuid();
        var oldRegisterOpId = Guid.CreateVersion7();
        var oldChangeOpId = Guid.CreateVersion7();
        var oldAddHotelOpId = Guid.CreateVersion7();
        var oldRenameHotelOpId = Guid.CreateVersion7();

        await using (var preUpgrade = new RoomManagementDbContext(new DbContextOptionsBuilder<RoomManagementDbContext>()
            .UseSqlServer(upgraded.ConnectionString, sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", RoomManagementDbContext.Schema))
            .ConfigureWarnings(w => w.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning))
            .Options))
        {
            await preUpgrade.Database.MigrateAsync("20261231190000_UserOperations");
            await preUpgrade.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO [rooms].[Rooms] ([Id], [HotelId], [Name], [Capacity], [Status], [Version])
                VALUES ({roomId}, {Hotels.A}, '101', 2, 'Active', {currentRoomVersion});
                INSERT INTO [rooms].[Hotels] ([Id], [Name], [Version])
                VALUES ({Hotels.A}, 'Hotel A', {currentHotelVersion});
                INSERT INTO [rooms].[UserOperations] ([UserId], [OperationId], [Fingerprint], [HotelId], [State], [Version], [AcceptedAt], [ExpiresAt])
                VALUES ('user:manager-a', {oldRegisterOpId}, 'legacy-reg-fp', {Hotels.A}, 'Done', {seenRoomVersion}, {DateTimeOffset.UtcNow}, {DateTimeOffset.UtcNow.AddDays(7).UtcTicks});
                INSERT INTO [rooms].[UserOperations] ([UserId], [OperationId], [Fingerprint], [HotelId], [State], [Version], [AcceptedAt], [ExpiresAt])
                VALUES ('user:manager-a', {oldChangeOpId}, 'legacy-chg-fp', {Hotels.A}, 'Done', {currentRoomVersion}, {DateTimeOffset.UtcNow}, {DateTimeOffset.UtcNow.AddDays(7).UtcTicks});
                INSERT INTO [rooms].[UserOperations] ([UserId], [OperationId], [Fingerprint], [HotelId], [State], [Version], [AcceptedAt], [ExpiresAt])
                VALUES ('user:manager-a', {oldAddHotelOpId}, 'legacy-addh-fp', {Hotels.A}, 'Done', {seenHotelVersion}, {DateTimeOffset.UtcNow}, {DateTimeOffset.UtcNow.AddDays(7).UtcTicks});
                INSERT INTO [rooms].[UserOperations] ([UserId], [OperationId], [Fingerprint], [HotelId], [State], [Version], [AcceptedAt], [ExpiresAt])
                VALUES ('user:manager-a', {oldRenameHotelOpId}, 'legacy-renh-fp', {Hotels.A}, 'Done', {currentHotelVersion}, {DateTimeOffset.UtcNow}, {DateTimeOffset.UtcNow.AddDays(7).UtcTicks});
                """);
        }

        // Act: start the upgraded host on the upgraded database and on an empty database.
        await using var upgradedHost = new MonolithSystem(Users.All, upgraded.ConnectionString);
        await using var freshHost = new MonolithSystem(Users.All, fresh.ConnectionString);
        var manager = upgradedHost.RoomManagement(Users.ManagerOfA);
        var freshManager = freshHost.RoomManagement(Users.ManagerOfA);
        _ = await freshManager.RoomsAsync();

        // Assert: tables, columns, and indexes match the empty freshly-migrated database.
        var upgradedSchema = await ReadSqlServerSchemaAsync(upgraded.ConnectionString);
        var freshSchema = await ReadSqlServerSchemaAsync(fresh.ConnectionString);
        upgradedSchema.Tables.Should().BeEquivalentTo(freshSchema.Tables);
        upgradedSchema.Tables.Should().NotContain("rooms.UserOperations").And.Contain("operations.Operations");
        upgradedSchema.Columns.Should().BeEquivalentTo(freshSchema.Columns);
        upgradedSchema.Indexes.Should().BeEquivalentTo(freshSchema.Indexes);

        // Existing rows kept their versions.
        (await manager.RoomsAsync()).Items.Single(r => r.RoomId == roomId).Version.Should().Be(currentRoomVersion.ToString());
        (await manager.HotelsAsync()).Items.Single(h => h.HotelId == Hotels.A).Version.Should().Be(currentHotelVersion.ToString());

        // Real pre-upgrade operations repeated across the upgrade are refused by id or seen version, never applied twice.
        await (await manager.PostAsJsonAsync("/api/room-management/rooms",
            new { roomId, hotelId = Hotels.A, name = "101", capacity = 2, operationId = oldRegisterOpId }))
            .ShouldBeRefusedAsync("room.already-registered");
        await (await manager.PostAsJsonAsync("/api/room-management/rooms/change",
            new { hotelId = Hotels.A, roomId, name = "Suite", capacity = 3, version = seenRoomVersion, operationId = oldChangeOpId }))
            .ShouldBeRefusedAsync("concurrency-conflict");
        await (await manager.PostAsJsonAsync("/api/room-management/hotels",
            new { hotelId = Hotels.A, name = "Hotel A", operationId = oldAddHotelOpId }))
            .ShouldBeRefusedAsync("hotel.already-added");
        await (await manager.PostAsJsonAsync("/api/room-management/hotels/rename",
            new { hotelId = Hotels.A, name = "Baltic", version = seenHotelVersion, operationId = oldRenameHotelOpId }))
            .ShouldBeRefusedAsync("concurrency-conflict");
    }

    private static async Task AssertSimultaneousAsync(HttpClient manager, RoomSaveBarrier barrier)
    {
        // Simultaneous room changes
        var roomId = await manager.RegisteredAsync(Hotels.A, "101");
        var roomVersion = (await manager.RoomsAsync()).Items.Single(r => r.RoomId == roomId).Version;
        barrier.Expect(2);
        var roomResponses = await Task.WhenAll(
            manager.PostAsJsonAsync("/api/room-management/rooms/change",
                new { hotelId = Hotels.A, roomId, name = "A", capacity = 3, operationId = Guid.CreateVersion7(), version = roomVersion }),
            manager.PostAsJsonAsync("/api/room-management/rooms/change",
                new { hotelId = Hotels.A, roomId, name = "B", capacity = 4, operationId = Guid.CreateVersion7(), version = roomVersion }));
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

    private static async Task RaceSameCreateIdsAsync(HttpClient first, HttpClient second)
    {
        var roomId = Guid.NewGuid();
        var roomResponses = await Task.WhenAll(
            first.PostAsJsonAsync("/api/room-management/rooms",
                new { roomId, hotelId = Hotels.A, name = "First", capacity = 2, operationId = Guid.CreateVersion7() }),
            second.PostAsJsonAsync("/api/room-management/rooms",
                new { roomId, hotelId = Hotels.A, name = "Second", capacity = 4, operationId = Guid.CreateVersion7() }));
        roomResponses.Select(r => r.StatusCode).Should().BeEquivalentTo([HttpStatusCode.OK, HttpStatusCode.Conflict]);
        await roomResponses.Single(r => r.StatusCode == HttpStatusCode.Conflict).ShouldBeRefusedAsync("room.already-registered");

        var hotelResponses = await Task.WhenAll(
            first.PostAsJsonAsync("/api/room-management/hotels",
                new { hotelId = Hotels.A, name = "First", operationId = Guid.CreateVersion7() }),
            second.PostAsJsonAsync("/api/room-management/hotels",
                new { hotelId = Hotels.A, name = "Second", operationId = Guid.CreateVersion7() }));
        hotelResponses.Select(r => r.StatusCode).Should().BeEquivalentTo([HttpStatusCode.OK, HttpStatusCode.Conflict]);
        await hotelResponses.Single(r => r.StatusCode == HttpStatusCode.Conflict).ShouldBeRefusedAsync("hotel.already-added");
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
                var payloads = await Task.WhenAll(responses.Select(x => x.Content.ReadAsByteArrayAsync()));
                payloads[0].Should().Equal(payloads[1]);
                Encoding.UTF8.GetString(payloads[0]).Should().NotContain("replayed");
                var answer = (await responses[0].Content.ReadFromJsonAsync<SavedAnswer>())!;
                version = (await first.RoomsAsync()).Items.Single(r => r.RoomId == roomId).Version;
                answer.Version.ToString().Should().Be(version);
            }
        }
    }

    private static async Task ExerciseHotelsAsync(HttpClient first, HttpClient other, Guid hotelId, KillConnection probe)
    {
        foreach (var killAt in new[] { 0, 1, 2 })
        {
            string? version = null;
            foreach (var path in new[] { "", "/rename", "/delete" })
            {
                var body = new { hotelId, name = $"H{killAt}{path}", version, operationId = Guid.CreateVersion7() };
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
                var payloads = await Task.WhenAll(responses.Select(x => x.Content.ReadAsByteArrayAsync()));
                payloads[0].Should().Equal(payloads[1]);
                Encoding.UTF8.GetString(payloads[0]).Should().NotContain("replayed");
                if (path == "/delete")
                {
                    Encoding.UTF8.GetString(payloads[0]).Should().NotContain("version");
                }
                else
                {
                    var answer = (await responses[0].Content.ReadFromJsonAsync<SavedAnswer>())!;
                    version = (await first.HotelsAsync()).Items.Single(h => h.HotelId == hotelId).Version;
                    answer.Version.ToString().Should().Be(version);
                }
            }
        }
    }

    private static async Task<(List<string> Tables, List<string> Columns, List<string> Indexes)> ReadSqlServerSchemaAsync(string connectionString)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();
        var tables = new List<string>();
        await using (var cmd = new SqlCommand("""
            SELECT TABLE_SCHEMA + '.' + TABLE_NAME
            FROM INFORMATION_SCHEMA.TABLES
            WHERE TABLE_TYPE = 'BASE TABLE' AND TABLE_NAME <> '__EFMigrationsHistory'
            ORDER BY 1
            """, connection))
        await using (var reader = await cmd.ExecuteReaderAsync())
        {
            while (await reader.ReadAsync()) tables.Add(reader.GetString(0));
        }

        var columns = new List<string>();
        await using (var cmd = new SqlCommand("""
            SELECT TABLE_SCHEMA + '.' + TABLE_NAME + '.' + COLUMN_NAME + ':' + DATA_TYPE + ':' + IS_NULLABLE
            FROM INFORMATION_SCHEMA.COLUMNS
            WHERE TABLE_NAME <> '__EFMigrationsHistory'
            ORDER BY 1
            """, connection))
        await using (var reader = await cmd.ExecuteReaderAsync())
        {
            while (await reader.ReadAsync()) columns.Add(reader.GetString(0));
        }

        var indexes = new List<string>();
        await using (var cmd = new SqlCommand("""
            SELECT s.name + '.' + t.name + '.' + i.name
            FROM sys.indexes i
            JOIN sys.tables t ON i.object_id = t.object_id
            JOIN sys.schemas s ON t.schema_id = s.schema_id
            WHERE i.name IS NOT NULL AND t.name <> '__EFMigrationsHistory'
            ORDER BY 1
            """, connection))
        await using (var reader = await cmd.ExecuteReaderAsync())
        {
            while (await reader.ReadAsync()) indexes.Add(reader.GetString(0));
        }

        return (tables, columns, indexes);
    }

    private sealed record SavedAnswer(Guid Version);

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

    // Cut the session after the Operations INSERT or after the Operations UPDATE, before commit.
    private sealed class KillConnection(string connectionString) : DbCommandInterceptor
    {
        public int Countdown { get; set; }

        public override async ValueTask<int> NonQueryExecutedAsync(DbCommand command, CommandExecutedEventData eventData,
            int result, CancellationToken cancellationToken = default)
        {
            if (Countdown > 0 && eventData.Context is OperationsDbContext &&
                command.CommandText.Contains("Operations") &&
                (command.CommandText.Contains("INSERT") || command.CommandText.Contains("UPDATE")) &&
                --Countdown == 0)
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
