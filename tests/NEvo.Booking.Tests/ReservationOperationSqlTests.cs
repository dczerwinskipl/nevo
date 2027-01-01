using System.Data.Common;
using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using NEvo.Booking.Availability.Contracts;
using NEvo.Booking.Hosting;
using NEvo.Booking.Reservations;
using NEvo.Booking.Tests.Monolith;
using NEvo.Booking.Tests.Scenarios;
using NEvo.Booking.Tests.Services;
using NEvo.Iam.Tests;
using static NEvo.Booking.Tests.Scenarios.FailureSteps;

namespace NEvo.Booking.Tests;

public sealed class ReservationOperationSqlTests
{
    [SqlServerTheory]
    [Trait("Category", "SqlServer")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Operations_OnTwoHosts_SurviveDuplicateRequestsAndKilledTransactions(bool split)
    {
        await using var database = await SqlServerDatabase.CreateAsync(readCommittedSnapshot: true);
        var probe = new KillConnection(database.ConnectionString);
        if (split)
        {
            await using var system = await ServicesSystem.StartAsync(new(Users.All)
            {
                SqlServerForReservations = database.ConnectionString,
                ConfigureReservations = settings => settings.Interceptors = [probe]
            });
            await using var other = system.AnotherReservationsHost();
            await ExerciseAsync(system, other.Client(system.Token(Module.Reservations, Users.ReceptionOfA)), probe);
        }
        else
        {
            await using var system = new MonolithSystem(Users.All, database.ConnectionString, null, probe);
            await using var other = new MonolithSystem(Users.All, database.ConnectionString);
            await ExerciseAsync(system, other.Reservations(Users.ReceptionOfA), probe);
        }
    }

    private static async Task ExerciseAsync(IBookingSystem system, HttpClient other, KillConnection probe)
    {
        var first = system.Reservations(Users.ReceptionOfA);
        foreach (var killAt in new[] { 0, 1, 2 })
        {
            var roomId = await system.ARoomAsync($"R{killAt}");
            var reservationId = Guid.NewGuid();
            Guid? version = null;
            foreach (var path in new[] { "", "/confirm", "/change-period", "/withdraw-change", "/cancel" })
            {
                var days = path.Length == 0 ? new Days(10, 15) : new Days(20, 25);
                var operationId = Guid.CreateVersion7();
                object body = path.Length == 0
                    ? new { reservationId, hotelId = Hotels.A, roomId, days.Start, days.End, operationId }
                    : path == "/change-period"
                        ? new { hotelId = Hotels.A, reservationId, days.Start, days.End, version, operationId }
                        : new { hotelId = Hotels.A, reservationId, version, operationId };
                Task<HttpResponseMessage> Send(HttpClient client) => client.PostAsJsonAsync("/api/reservations" + path, body);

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
                var bodies = await Task.WhenAll(responses.Select(x => x.Content.ReadAsByteArrayAsync()));
                bodies[1].Should().Equal(bodies[0]);
                var answers = await Task.WhenAll(responses.Select(x => x.Content.ReadFromJsonAsync<Answer>()));
                var currentVersion = Guid.Parse((await first.ReservationAsync(reservationId)).Version);
                answers.Should().OnlyContain(x => x!.Version == currentVersion);
                version = currentVersion;
            }
        }
    }

    [SqlServerTheory]
    [Trait("Category", "SqlServer")]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public async Task Operations_LostCommitAcknowledgementOnEitherSideOfCommit_RecoversCleanly(bool split, bool failAfterCommit)
    {
        // Arrange
        await using var database = await SqlServerDatabase.CreateAsync(readCommittedSnapshot: true);
        var ackProbe = new LoseCommitAcknowledgement(failAfterCommit);
        if (split)
        {
            await using var system = await ServicesSystem.StartAsync(new(Users.All)
            {
                SqlServerForReservations = database.ConnectionString,
                ConfigureReservations = settings => settings.Interceptors = [ackProbe]
            });
            await using var other = system.AnotherReservationsHost();
            await ExerciseLostCommitAckAsync(system, other.Client(system.Token(Module.Reservations, Users.ReceptionOfA)), ackProbe);
        }
        else
        {
            await using var system = new MonolithSystem(Users.All, database.ConnectionString, null, ackProbe);
            await using var other = new MonolithSystem(Users.All, database.ConnectionString);
            await ExerciseLostCommitAckAsync(system, other.Reservations(Users.ReceptionOfA), ackProbe);
        }
    }

    private static async Task ExerciseLostCommitAckAsync(IBookingSystem system, HttpClient other, LoseCommitAcknowledgement probe)
    {
        var first = system.Reservations(Users.ReceptionOfA);
        var roomId = await system.ARoomAsync("R-ack");
        var reservationId = Guid.NewGuid();
        var operationId = Guid.CreateVersion7();
        var body = new { reservationId, hotelId = Hotels.A, roomId, Stay.Start, Stay.End, operationId };

        // Act: first attempt loses its commit acknowledgement before or after SQL Server commits.
        probe.Armed = true;
        var lost = await first.PostAsJsonAsync("/api/reservations", body);
        var retry = await other.PostAsJsonAsync("/api/reservations", body);

        // Assert
        ((int)lost.StatusCode).Should().BeGreaterThanOrEqualTo(500);
        await retry.ShouldBeOkAsync();
        var saved = (await retry.Content.ReadFromJsonAsync<Answer>())!;
        (await first.ReservationAsync(reservationId)).Version.Should().Be(saved.Version.ToString());
        (await first.ReservationsAsync()).Total.Should().Be(1);
    }

    [SqlServerTheory]
    [Trait("Category", "SqlServer")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Operations_SameIdentityWithDifferentDaysAtTwoHosts_RefusesSecondAfterFirstSucceeds(bool split)
    {
        // Arrange
        await using var reservations = await SqlServerDatabase.CreateAsync(readCommittedSnapshot: true);
        if (split)
        {
            await using var availability = await SqlServerDatabase.CreateAsync(readCommittedSnapshot: true);
            await using var system = await ServicesSystem.StartAsync(new(Users.All)
            {
                SqlServerForReservations = reservations.ConnectionString,
                SqlServerForAvailability = availability.ConnectionString
            });
            await using var other = system.AnotherReservationsHost();
            await RaceDifferentDaysAfterSuccessAsync(system, other.Client(system.Token(Module.Reservations, Users.ReceptionOfA)));
        }
        else
        {
            await using var system = new MonolithSystem(Users.All, reservations.ConnectionString);
            await using var other = new MonolithSystem(Users.All, reservations.ConnectionString);
            await RaceDifferentDaysAfterSuccessAsync(system, other.Reservations(Users.ReceptionOfA));
        }
    }

    [SqlServerTheory]
    [Trait("Category", "SqlServer")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Operations_SameIdentityWithDifferentDaysAfterFailedHoldAtTwoHosts_HoldsAndConfirmsSecondTry(bool split)
    {
        // Arrange
        await using var reservations = await SqlServerDatabase.CreateAsync(readCommittedSnapshot: true);
        var commands = new DispatchProbe { FailAfter = typeof(HoldRoom), SkipRelease = true };
        if (split)
        {
            await using var availability = await SqlServerDatabase.CreateAsync(readCommittedSnapshot: true);
            await using var system = await ServicesSystem.StartAsync(new(Users.All)
            {
                SqlServerForReservations = reservations.ConnectionString,
                SqlServerForAvailability = availability.ConnectionString,
                ConfigureReservations = settings => settings.Services = commands.Use
            });
            await using var other = system.AnotherReservationsHost();
            await RetryDifferentDaysAfterFailedHoldAsync(system, other.Client(system.Token(Module.Reservations, Users.ReceptionOfA)));
        }
        else
        {
            await using var system = new MonolithSystem(Users.All, reservations.ConnectionString, commands.Use);
            await using var other = new MonolithSystem(Users.All, reservations.ConnectionString);
            await RetryDifferentDaysAfterFailedHoldAsync(system, other.Reservations(Users.ReceptionOfA));
        }
    }

    [SqlServerTheory]
    [Trait("Category", "SqlServer")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Operations_SimultaneousDifferentDaysWhileFirstFailsAfterHoldAtTwoHosts_SecondWinsAndConfirms(bool split)
    {
        // Arrange: hold the first request in its transaction right after its hold, while the second arrives at the second host
        // with the same OperationId and different days, then let the first fail and roll back.
        await using var reservations = await SqlServerDatabase.CreateAsync(readCommittedSnapshot: true);
        var barrier = new PauseAfterOperationClaim();
        var commands = new DispatchProbe { FailAfter = typeof(HoldRoom), SkipRelease = true };
        if (split)
        {
            await using var availability = await SqlServerDatabase.CreateAsync(readCommittedSnapshot: true);
            await using var system = await ServicesSystem.StartAsync(new(Users.All)
            {
                SqlServerForReservations = reservations.ConnectionString,
                SqlServerForAvailability = availability.ConnectionString,
                ConfigureReservations = settings =>
                {
                    settings.Services = commands.Use;
                    settings.Interceptors = [barrier];
                }
            });
            await using var other = system.AnotherReservationsHost();
            await RaceSimultaneousDifferentDaysWhileFirstFailsAsync(
                system, other.Client(system.Token(Module.Reservations, Users.ReceptionOfA)), barrier);
        }
        else
        {
            await using var system = new MonolithSystem(Users.All, reservations.ConnectionString, commands.Use, barrier);
            await using var other = new MonolithSystem(Users.All, reservations.ConnectionString);
            await RaceSimultaneousDifferentDaysWhileFirstFailsAsync(system, other.Reservations(Users.ReceptionOfA), barrier);
        }
    }

    [SqlServerFact]
    [Trait("Category", "SqlServer")]
    public async Task ReservationsDatabase_UpgradedFromUserOperations_MatchesEmptySchemaAndGuardsLostAnswersAcrossUpgrade()
    {
        // Arrange: create an upgraded database at the previous migration with an existing reservation and old UserOperations row.
        await using var upgraded = await SqlServerDatabase.CreateAsync(readCommittedSnapshot: true);
        await using var fresh = await SqlServerDatabase.CreateAsync(readCommittedSnapshot: true);

        var reservationId = Guid.NewGuid();
        var roomId = Guid.NewGuid();
        var existingVersion = Guid.NewGuid();
        var oldOperationId = Guid.CreateVersion7();

        await using (var preUpgrade = new ReservationsDbContext(new DbContextOptionsBuilder<ReservationsDbContext>()
            .UseSqlServer(upgraded.ConnectionString, sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", ReservationsDbContext.Schema))
            .Options))
        {
            await preUpgrade.Database.MigrateAsync("20261231175105_UserOperations");
            await preUpgrade.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO [reservations].[Reservations] ([Id], [HotelId], [RoomId], [HoldId], [ConfirmBy], [Status], [Version], [Start], [End])
                VALUES ({reservationId}, {Hotels.A}, {roomId}, {Guid.NewGuid()}, {DateTimeOffset.UtcNow.AddMinutes(15)}, 'Pending', {existingVersion}, {Stay.Start}, {Stay.End});
                INSERT INTO [reservations].[UserOperations] ([UserId], [OperationId], [Fingerprint], [HotelId], [State], [Version], [AcceptedAt], [ExpiresAt])
                VALUES ('legacy-user', {oldOperationId}, 'legacy-fp', {Hotels.A}, 'Done', {existingVersion}, {DateTimeOffset.UtcNow}, {DateTimeOffset.UtcNow.AddDays(7).UtcTicks});
                """);
        }

        // Act: start the upgraded host on the upgraded database and on an empty database.
        await using var upgradedHost = new MonolithSystem(Users.All, upgraded.ConnectionString);
        await using var freshHost = new MonolithSystem(Users.All, fresh.ConnectionString);
        var reception = upgradedHost.Reservations(Users.ReceptionOfA);
        var freshReception = freshHost.Reservations(Users.ReceptionOfA);
        _ = await freshReception.ReservationsAsync();

        // Assert: schema matches empty database (reservations.UserOperations gone, operations.Operations present).
        var upgradedTables = await ListSqlServerTablesAsync(upgraded.ConnectionString);
        var freshTables = await ListSqlServerTablesAsync(fresh.ConnectionString);
        upgradedTables.Should().BeEquivalentTo(freshTables);
        upgradedTables.Should().NotContain("reservations.UserOperations").And.Contain("operations.Operations");

        // Existing reservation kept its version.
        var existing = await reception.ReservationAsync(reservationId);
        existing.Version.Should().Be(existingVersion.ToString());

        // Lost answers repeated across the upgrade are refused by id or stale version, never applied twice.
        await (await reception.PostAsJsonAsync("/api/reservations",
            new { reservationId, hotelId = Hotels.A, roomId, Stay.Start, Stay.End, operationId = oldOperationId }))
            .ShouldBeRefusedAsync("reservation.already-made");
        await (await reception.PostAsJsonAsync("/api/reservations/cancel",
            new { hotelId = Hotels.A, reservationId, version = Guid.NewGuid(), operationId = Guid.CreateVersion7() }))
            .ShouldBeRefusedAsync("concurrency-conflict");
    }

    private static async Task RaceDifferentDaysAfterSuccessAsync(IBookingSystem system, HttpClient other)
    {
        var first = system.Reservations(Users.ReceptionOfA);
        var roomId = await system.ARoomAsync("R-race");
        var reservationId = Guid.NewGuid();
        var operationId = Guid.CreateVersion7();

        // Act
        var responses = await Task.WhenAll(
            first.PostAsJsonAsync("/api/reservations", new { reservationId, hotelId = Hotels.A, roomId, Stay.Start, Stay.End, operationId }),
            other.PostAsJsonAsync("/api/reservations", new { reservationId, hotelId = Hotels.A, roomId, Later.Start, Later.End, operationId }));

        // Assert
        var succeeded = responses.Single(r => r.StatusCode == HttpStatusCode.OK);
        var refused = responses.Single(r => r != succeeded);
        await refused.ShouldBeRefusedAsync("operation.reused");
        var stored = await first.ReservationAsync(reservationId);
        var winningDays = stored.Start == Stay.Start ? Stay : Later;
        var losingDays = winningDays == Stay ? Later : Stay;
        await system.ShouldBeTakenAsync(roomId, winningDays);
        await system.ShouldBeFreeAsync(roomId, losingDays);
        await (await first.ConfirmAsync(reservationId)).ShouldBeOkAsync();
        system.Clock.Advance(MoreThanTheTimeToConfirm);
        await system.ShouldBeTakenAsync(roomId, winningDays);
    }

    private static async Task RetryDifferentDaysAfterFailedHoldAsync(IBookingSystem system, HttpClient other)
    {
        // Arrange
        var first = system.Reservations(Users.ReceptionOfA);
        var roomId = await system.ARoomAsync("R-fail");
        var reservationId = Guid.NewGuid();
        var operationId = Guid.CreateVersion7();
        (await first.PostAsJsonAsync("/api/reservations",
            new { reservationId, hotelId = Hotels.A, roomId, Stay.Start, Stay.End, operationId }))
            .StatusCode.Should().Be(HttpStatusCode.InternalServerError);

        // Act
        await (await other.PostAsJsonAsync("/api/reservations",
            new { reservationId, hotelId = Hotels.A, roomId, Later.Start, Later.End, operationId }))
            .ShouldBeOkAsync();

        // Assert
        await system.ShouldBeAsync(reservationId, "Pending", Later);
        await system.ShouldBeTakenAsync(roomId, Later);
        await (await other.ConfirmAsync(reservationId)).ShouldBeOkAsync();
        await system.ShouldBeAsync(reservationId, "Confirmed", Later);
        system.Clock.Advance(MoreThanTheTimeToConfirm);
        await system.ShouldBeTakenAsync(roomId, Later);
        await system.ShouldBeFreeAsync(roomId, Stay);
    }

    private static async Task RaceSimultaneousDifferentDaysWhileFirstFailsAsync(
        IBookingSystem system, HttpClient other, PauseAfterOperationClaim barrier)
    {
        // Arrange
        var first = system.Reservations(Users.ReceptionOfA);
        var roomId = await system.ARoomAsync("R-sim-fail");
        var reservationId = Guid.NewGuid();
        var operationId = Guid.CreateVersion7();
        barrier.Armed = true;

        // Act: start the first request; once it holds the Operations PK lock, start the second request at the other host,
        // then release the first so it holds Stay and fails after its hold, rolling back its Operations claim.
        var firstRequest = first.PostAsJsonAsync("/api/reservations",
            new { reservationId, hotelId = Hotels.A, roomId, Stay.Start, Stay.End, operationId });
        await barrier.Claimed.Task.WaitAsync(TimeSpan.FromSeconds(20));

        var secondRequest = other.PostAsJsonAsync("/api/reservations",
            new { reservationId, hotelId = Hotels.A, roomId, Later.Start, Later.End, operationId });
        // Give the second host a moment to reach the PK lock on operations.Operations before the first rolls back.
        await Task.Delay(150);
        barrier.Release.TrySetResult();

        var firstResponse = await firstRequest;
        var secondResponse = await secondRequest;

        // Assert
        firstResponse.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        await secondResponse.ShouldBeOkAsync();
        await system.ShouldBeAsync(reservationId, "Pending", Later);
        await system.ShouldBeTakenAsync(roomId, Later);
        await (await other.ConfirmAsync(reservationId)).ShouldBeOkAsync();
        await system.ShouldBeAsync(reservationId, "Confirmed", Later);
        system.Clock.Advance(MoreThanTheTimeToConfirm);
        await system.ShouldBeTakenAsync(roomId, Later);
        await system.ShouldBeFreeAsync(roomId, Stay);
    }

    private static async Task<List<string>> ListSqlServerTablesAsync(string connectionString)
    {
        var tables = new List<string>();
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT TABLE_SCHEMA + '.' + TABLE_NAME FROM INFORMATION_SCHEMA.TABLES WHERE TABLE_TYPE = 'BASE TABLE' AND TABLE_NAME <> '__EFMigrationsHistory'";
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            tables.Add(reader.GetString(0));
        }

        return tables;
    }

    private sealed record Answer(Guid Version);

    // Cut the session from outside after the Operations claim INSERT or after the result UPDATE, before commit.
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

    // Simulates a lost commit acknowledgement either immediately before COMMIT or immediately after COMMIT.
    private sealed class LoseCommitAcknowledgement(bool failAfterCommit) : DbTransactionInterceptor
    {
        public bool Armed { get; set; }

        public override ValueTask<InterceptionResult> TransactionCommittingAsync(
            DbTransaction transaction, TransactionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default)
        {
            if (Armed && !failAfterCommit && eventData.Context is OperationsDbContext or ReservationsDbContext)
            {
                Armed = false;
                throw new InvalidOperationException("Simulated connection loss before commit.");
            }

            return ValueTask.FromResult(result);
        }

        public override Task TransactionCommittedAsync(
            DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default)
        {
            if (Armed && failAfterCommit && eventData.Context is OperationsDbContext or ReservationsDbContext)
            {
                Armed = false;
                throw new InvalidOperationException("Simulated lost commit acknowledgement after commit.");
            }

            return Task.CompletedTask;
        }
    }

    // Holds the first request inside its open transaction right after claiming the Operations row.
    private sealed class PauseAfterOperationClaim : DbCommandInterceptor
    {
        public bool Armed { get; set; }
        public TaskCompletionSource Claimed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override async ValueTask<int> NonQueryExecutedAsync(DbCommand command, CommandExecutedEventData eventData,
            int result, CancellationToken cancellationToken = default)
        {
            if (Armed && eventData.Context is OperationsDbContext && command.CommandText.Contains("INSERT"))
            {
                Armed = false;
                Claimed.TrySetResult();
                await Release.Task.WaitAsync(cancellationToken);
            }

            return result;
        }
    }
}
