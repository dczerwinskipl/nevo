using System.Data.Common;
using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using NEvo.Booking.Availability.Contracts;
using NEvo.Booking.Operations;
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
            string? version = null;
            foreach (var path in new[] { "", "/confirm", "/change-period", "/withdraw-change", "/cancel" })
            {
                var days = path.Length == 0 ? new Days(10, 15) : new Days(20, 25);
                var body = new { reservationId, hotelId = Hotels.A, roomId, days.Start, days.End, version,
                    operationId = Guid.CreateVersion7() };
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
                var answers = await Task.WhenAll(responses.Select(x => x.Content.ReadFromJsonAsync<Answer>()));
                answers.Select(x => x!.Replayed).Should().BeEquivalentTo([false, true]);
                version = (await first.ReservationAsync(reservationId)).Version;
                answers.Should().OnlyContain(x => x!.Version == version);
            }
        }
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
        var first = system.Reservations(Users.ReceptionOfA);
        var roomId = await system.ARoomAsync("R-fail");
        var reservationId = Guid.NewGuid();
        var operationId = Guid.CreateVersion7();

        // Act
        (await first.PostAsJsonAsync("/api/reservations",
            new { reservationId, hotelId = Hotels.A, roomId, Stay.Start, Stay.End, operationId }))
            .StatusCode.Should().Be(HttpStatusCode.InternalServerError);

        await using (var scope = system.ServicesOf(Module.Reservations).CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ReservationsDbContext>();
            await db.Set<UserOperation>().Where(x => x.OperationId == operationId && x.State == Outcome.Open).ExecuteDeleteAsync();
        }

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

    private sealed record Answer(bool Replayed, string Version);

    // Cut the session after the row lock or after the Done update, before commit.
    private sealed class KillConnection(string connectionString) : DbCommandInterceptor
    {
        public int Countdown { get; set; }

        public override async ValueTask<int> NonQueryExecutedAsync(DbCommand command, CommandExecutedEventData eventData,
            int result, CancellationToken cancellationToken = default)
        {
            if (Countdown > 0 && eventData.Context is ReservationsDbContext &&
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
