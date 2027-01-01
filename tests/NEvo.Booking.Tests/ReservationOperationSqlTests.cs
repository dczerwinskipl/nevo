using System.Data.Common;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using NEvo.Booking.Availability;
using NEvo.Booking.Availability.Contracts;
using NEvo.Booking.Availability.Domain;
using NEvo.Booking.Availability.Persistence;
using NEvo.Booking.Hosting;
using NEvo.Booking.Reservations.Persistence;
using NEvo.Booking.Tests.Monolith;
using NEvo.Booking.Tests.Scenarios;
using NEvo.Booking.Tests.Services;
using NEvo.Iam.Tests;
using static NEvo.Booking.Tests.Scenarios.FailureSteps;

namespace NEvo.Booking.Tests;

public sealed class ReservationOperationSqlTests
{
    private static readonly Days Latest = new(26, 30);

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

                probe.Reset(killAt);
                byte[]? killedOkBytes = null;
                if (killAt > 0)
                {
                    // A kill after the claim is repaired by the host retry (200); a kill after the result update may answer 5xx or 200.
                    var afterKill = await Send(first);
                    probe.Fired.Should().Be(1, $"killAt={killAt} path={path} must terminate the SQL session");
                    probe.Countdown.Should().Be(0);
                    if (afterKill.StatusCode == HttpStatusCode.OK)
                    {
                        killedOkBytes = await afterKill.Content.ReadAsByteArrayAsync();
                    }
                    else
                    {
                        ((int)afterKill.StatusCode).Should().BeGreaterThanOrEqualTo(500);
                    }
                }

                var responses = await Task.WhenAll(Send(other), Send(first));
                foreach (var response in responses)
                    await response.ShouldBeOkAsync();
                var bodies = await Task.WhenAll(responses.Select(x => x.Content.ReadAsByteArrayAsync()));
                bodies[1].Should().Equal(bodies[0]);
                if (killedOkBytes is not null)
                {
                    killedOkBytes.Should().Equal(bodies[0]);
                }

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
        using var ackProbe = new LoseSqlCommitAcknowledgement(database.ConnectionString, failAfterCommit);
        if (split)
        {
            await using var system = await ServicesSystem.StartAsync(new(Users.All)
            {
                SqlServerForReservations = database.ConnectionString
            });
            await using var other = system.AnotherReservationsHost();
            await ExerciseLostCommitAckAsync(system, other.Client(system.Token(Module.Reservations, Users.ReceptionOfA)), ackProbe);
        }
        else
        {
            await using var system = new MonolithSystem(Users.All, database.ConnectionString);
            await using var other = new MonolithSystem(Users.All, database.ConnectionString);
            await ExerciseLostCommitAckAsync(system, other.Reservations(Users.ReceptionOfA), ackProbe);
        }
    }

    private static async Task ExerciseLostCommitAckAsync(IBookingSystem system, HttpClient other, LoseSqlCommitAcknowledgement probe)
    {
        var first = system.Reservations(Users.ReceptionOfA);
        var roomId = await system.ARoomAsync("R-ack");
        var reservationId = Guid.NewGuid();
        var operationId = Guid.CreateVersion7();
        var body = new { reservationId, hotelId = Hotels.A, roomId, Stay.Start, Stay.End, operationId };

        // Act: first attempt loses its commit acknowledgement before or after SQL Server commits.
        probe.Arm();
        var lost = await first.PostAsJsonAsync("/api/reservations", body);
        var retry = await other.PostAsJsonAsync("/api/reservations", body);

        // Assert
        probe.Fired.Should().Be(1, "the commit diagnostic hook must fire on the shared transaction commit");
        ((int)lost.StatusCode).Should().BeGreaterThanOrEqualTo(500);
        await retry.ShouldBeOkAsync();
        var saved = (await retry.Content.ReadFromJsonAsync<Answer>())!;
        (await first.ReservationAsync(reservationId)).Version.Should().Be(saved.Version.ToString());
        (await first.ReservationsAsync()).Total.Should().Be(1);
    }

    [SqlServerTheory]
    [Trait("Category", "SqlServer")]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public async Task Operations_SameIdentityWithDifferentDaysAtTwoHosts_RefusesSecondAfterFirstSucceeds(bool split, bool proposal)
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
            await RaceDifferentDaysAfterSuccessAsync(system, other.Client(system.Token(Module.Reservations, Users.ReceptionOfA)), proposal);
        }
        else
        {
            await using var system = new MonolithSystem(Users.All, reservations.ConnectionString);
            await using var other = new MonolithSystem(Users.All, reservations.ConnectionString);
            await RaceDifferentDaysAfterSuccessAsync(system, other.Reservations(Users.ReceptionOfA), proposal);
        }
    }

    [SqlServerTheory]
    [Trait("Category", "SqlServer")]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public async Task Operations_SameIdentityWithDifferentDaysAfterFailedHoldAtTwoHosts_HoldsAndConfirmsSecondTry(bool split, bool proposal)
    {
        // Arrange
        await using var reservations = await SqlServerDatabase.CreateAsync(readCommittedSnapshot: true);
        var commands = new DispatchProbe();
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
            await RetryDifferentDaysAfterFailedHoldAsync(system, other.Client(system.Token(Module.Reservations, Users.ReceptionOfA)), commands, proposal);
        }
        else
        {
            await using var system = new MonolithSystem(Users.All, reservations.ConnectionString, commands.Use);
            await using var other = new MonolithSystem(Users.All, reservations.ConnectionString);
            await RetryDifferentDaysAfterFailedHoldAsync(system, other.Reservations(Users.ReceptionOfA), commands, proposal);
        }
    }

    [SqlServerTheory]
    [Trait("Category", "SqlServer")]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public async Task Operations_SimultaneousDifferentDaysWhileFirstFailsAfterHoldAtTwoHosts_SecondWinsAndConfirms(bool split, bool proposal)
    {
        // Arrange: hold the first request in its transaction right after claiming the Operations row, while the second arrives at
        // the second host with the same OperationId and different days, then let the first fail after its hold and roll back.
        await using var reservations = await SqlServerDatabase.CreateAsync(readCommittedSnapshot: true);
        var barrier = new PauseAfterOperationClaim();
        var commands = new DispatchProbe();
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
                system, other.Client(system.Token(Module.Reservations, Users.ReceptionOfA)), commands, barrier, proposal);
        }
        else
        {
            await using var system = new MonolithSystem(Users.All, reservations.ConnectionString, commands.Use, barrier);
            await using var other = new MonolithSystem(Users.All, reservations.ConnectionString);
            await RaceSimultaneousDifferentDaysWhileFirstFailsAsync(system, other.Reservations(Users.ReceptionOfA), commands, barrier, proposal);
        }
    }

    [SqlServerTheory]
    [Trait("Category", "SqlServer")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Reserve_SimultaneousDifferentOperationsWithSameReservationId_OneWinsAndOtherRefusesAsAlreadyMade(bool split)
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
            await RaceSameReservationIdAsync(system, other.Client(system.Token(Module.Reservations, Users.ReceptionOfA)));
        }
        else
        {
            await using var system = new MonolithSystem(Users.All, reservations.ConnectionString);
            await using var other = new MonolithSystem(Users.All, reservations.ConnectionString);
            await RaceSameReservationIdAsync(system, other.Reservations(Users.ReceptionOfA));
        }
    }

    [SqlServerTheory]
    [Trait("Category", "SqlServer")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ReserveAgain_OnTwoHosts_SurvivesDuplicateRequestsAndKilledTransactions(bool split)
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
            await ExerciseReserveAgainAsync(system, other.Client(system.Token(Module.Reservations, Users.ReceptionOfA)), probe);
        }
        else
        {
            await using var system = new MonolithSystem(Users.All, database.ConnectionString, null, probe);
            await using var other = new MonolithSystem(Users.All, database.ConnectionString) { Clock = system.Clock };
            await ExerciseReserveAgainAsync(system, other.Reservations(Users.ReceptionOfA), probe);
        }
    }

    private static async Task ExerciseReserveAgainAsync(IBookingSystem system, HttpClient other, KillConnection probe)
    {
        var first = system.Reservations(Users.ReceptionOfA);
        foreach (var killAt in new[] { 0, 1, 2 })
        {
            var request = (await system.RanOutAsync(await system.ARoomAsync($"R{killAt}"), Stay))[0];
            probe.Reset(killAt);
            byte[]? killedOkBytes = null;
            if (killAt > 0)
            {
                var afterKill = await first.ReserveAgainAsync(request);
                probe.Fired.Should().Be(1, $"killAt={killAt} must terminate the SQL session");
                if (afterKill.StatusCode == HttpStatusCode.OK)
                {
                    killedOkBytes = await afterKill.Content.ReadAsByteArrayAsync();
                }
                else
                {
                    ((int)afterKill.StatusCode).Should().BeGreaterThanOrEqualTo(500);
                }
            }

            var responses = await Task.WhenAll(other.ReserveAgainAsync(request), first.ReserveAgainAsync(request));
            foreach (var response in responses)
                await response.ShouldBeOkAsync();
            var bodies = await Task.WhenAll(responses.Select(x => x.Content.ReadAsByteArrayAsync()));
            bodies[1].Should().Equal(bodies[0]);
            if (killedOkBytes is not null)
            {
                killedOkBytes.Should().Equal(bodies[0]);
            }

            await system.ShouldBeAsync(request.ReservationId, "Cancelled", Stay);
            await system.ShouldBeAsync(request.NewReservationId, "Pending", Stay);
        }

        (await first.ReservationsAsync("?take=100")).Total.Should().Be(6);
    }

    [SqlServerTheory]
    [Trait("Category", "SqlServer")]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public async Task ReserveAgain_LostCommitAcknowledgementOnEitherSideOfCommit_StoresBothOrNeitherAndRecovers(
        bool split, bool failAfterCommit)
    {
        // Arrange
        await using var database = await SqlServerDatabase.CreateAsync(readCommittedSnapshot: true);
        using var probe = new LoseSqlCommitAcknowledgement(database.ConnectionString, failAfterCommit);
        if (split)
        {
            await using var system = await ServicesSystem.StartAsync(new(Users.All)
            {
                SqlServerForReservations = database.ConnectionString
            });
            await using var other = system.AnotherReservationsHost();
            await ExerciseReserveAgainLostCommitAckAsync(
                system, other.Client(system.Token(Module.Reservations, Users.ReceptionOfA)), probe, failAfterCommit);
        }
        else
        {
            await using var system = new MonolithSystem(Users.All, database.ConnectionString);
            await using var other = new MonolithSystem(Users.All, database.ConnectionString) { Clock = system.Clock };
            await ExerciseReserveAgainLostCommitAckAsync(system, other.Reservations(Users.ReceptionOfA), probe, failAfterCommit);
        }
    }

    private static async Task ExerciseReserveAgainLostCommitAckAsync(
        IBookingSystem system, HttpClient other, LoseSqlCommitAcknowledgement probe, bool committed)
    {
        var first = system.Reservations(Users.ReceptionOfA);
        var request = (await system.RanOutAsync(await system.ARoomAsync("R-ack"), Stay))[0];

        // Act
        probe.Arm();
        var lost = await first.ReserveAgainAsync(request);
        var stored = (await first.ReservationsAsync()).Total;
        var retry = await other.ReserveAgainAsync(request);

        // Assert
        probe.Fired.Should().Be(1);
        ((int)lost.StatusCode).Should().BeGreaterThanOrEqualTo(500);
        stored.Should().Be(committed ? 2 : 1, "both changes are committed or none");
        await retry.ShouldBeOkAsync();
        await system.ShouldBeAsync(request.ReservationId, "Cancelled", Stay);
        await system.ShouldBeAsync(request.NewReservationId, "Pending", Stay);
        (await first.ReservationsAsync()).Total.Should().Be(2);
    }

    [SqlServerTheory]
    [Trait("Category", "SqlServer")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ReserveAgain_TwoOperationsAtTheSameMoment_ExactlyOneWins(bool split)
    {
        await OnTwoHostsAsync(split, async (system, other, _, _) =>
        {
            // Arrange
            var first = system.Reservations(Users.ReceptionOfA);
            var request = (await system.RanOutAsync(await system.ARoomAsync("R-two"), Stay))[0];
            var second = request with { NewReservationId = Guid.NewGuid(), OperationId = Guid.CreateVersion7() };

            // Act
            var responses = await Task.WhenAll(first.ReserveAgainAsync(request), other.ReserveAgainAsync(second));

            // Assert
            var winner = responses.Single(r => r.StatusCode == HttpStatusCode.OK);
            await responses.Single(r => r != winner).ShouldBeRefusedAsync("concurrency-conflict");
            (await first.ReservationsAsync()).Total.Should().Be(2);
        });
    }

    [SqlServerTheory]
    [Trait("Category", "SqlServer")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ReserveAgain_TwoReservationsOfOneRoomAtTheSameMoment_OneWinsAndOtherFindsTheRoomTaken(bool split)
    {
        // Arrange: both have asked Availability and read the room before either writes its hold.
        var barrier = new BothAtSave(db => db is AvailabilityDbContext && db.ChangeTracker.Entries<Claim>()
            .Any(claim => claim.State == EntityState.Added));
        await OnTwoHostsAtSaveAsync(split, barrier, atAvailability: true, async (system, other) =>
        {
            var first = system.Reservations(Users.ReceptionOfA);
            var roomId = await system.ARoomAsync("R-room");
            var a = (await system.RanOutAsync(roomId, Stay))[0];
            var b = (await system.RanOutAsync(roomId, Stay))[0];
            barrier.Armed = true;

            // Act
            var responses = await Task.WhenAll(first.ReserveAgainAsync(a), other.ReserveAgainAsync(b));

            // Assert
            barrier.Met.Should().BeTrue("both must write the room at the same moment");
            var winner = responses.Single(r => r.StatusCode == HttpStatusCode.OK);
            await responses.Single(r => r != winner).ShouldBeRefusedAsync("room.not-available");
            var (won, lost) = winner == responses[0] ? (a, b) : (b, a);
            await system.ShouldBeAsync(lost.ReservationId, "Pending", Stay);
            await system.ShouldBeAsync(won.ReservationId, "Cancelled", Stay);
            await (await first.ConfirmAsync(won.NewReservationId)).ShouldBeOkAsync();
        });
    }

    [SqlServerTheory]
    [Trait("Category", "SqlServer")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ReserveAgain_SimultaneousCommandsWithSameNewId_OneWinsAndOtherRefusesAsAlreadyMade(bool split)
    {
        // Arrange: both have found the new id free before either inserts it.
        var barrier = new BothAtSave(db => db is ReservationsDbContext && db.ChangeTracker.Entries<Reservations.Domain.Reservation>()
            .Any(reservation => reservation.State == EntityState.Added));
        await OnTwoHostsAtSaveAsync(split, barrier, atAvailability: false, async (system, other) =>
        {
            var first = system.Reservations(Users.ReceptionOfA);
            var requests = await system.RanOutAsync(await system.ARoomAsync("R-id"), Stay, Later);
            var second = requests[1] with { NewReservationId = requests[0].NewReservationId };
            barrier.Armed = true;

            // Act
            var responses = await Task.WhenAll(first.ReserveAgainAsync(requests[0]), other.ReserveAgainAsync(second));

            // Assert
            barrier.Met.Should().BeTrue("both must insert at the same moment");
            var winner = responses.Single(r => r.StatusCode == HttpStatusCode.OK);
            await responses.Single(r => r != winner).ShouldBeRefusedAsync("reservation.already-made");
            var (lost, days) = winner == responses[0] ? (second, Later) : (requests[0], Stay);
            await system.ShouldBeAsync(lost.ReservationId, "Pending", days);
            (await first.ReservationsAsync()).Total.Should().Be(3);
        });
    }

    /// <summary>Two hosts of Reservations that both stop at <paramref name="barrier"/>, in Availability or in Reservations.</summary>
    private static async Task OnTwoHostsAtSaveAsync(
        bool split, BothAtSave barrier, bool atAvailability, Func<IBookingSystem, HttpClient, Task> exercise)
    {
        await using var reservations = await SqlServerDatabase.CreateAsync(readCommittedSnapshot: true);
        if (split)
        {
            await using var availability = await SqlServerDatabase.CreateAsync(readCommittedSnapshot: true);
            await using var system = await ServicesSystem.StartAsync(new(Users.All)
            {
                SqlServerForReservations = reservations.ConnectionString,
                SqlServerForAvailability = availability.ConnectionString,
                Configure = (_, settings) => settings.Interceptors = atAvailability ? [.. settings.Interceptors, barrier] : settings.Interceptors,
                ConfigureReservations = settings => settings.Interceptors = atAvailability ? [] : [barrier]
            });
            await using var other = system.AnotherReservationsHost(atAvailability ? [] : [barrier]);
            await exercise(system, other.Client(system.Token(Module.Reservations, Users.ReceptionOfA)));
        }
        else
        {
            await using var system = new MonolithSystem(Users.All, reservations.ConnectionString, null, barrier);
            await using var other = new MonolithSystem(Users.All, reservations.ConnectionString, null, barrier) { Clock = system.Clock };
            await exercise(system, other.Reservations(Users.ReceptionOfA));
        }
    }

    /// <summary>T48: one identity, the contents of two reservations with different days.</summary>
    [SqlServerTheory]
    [Trait("Category", "SqlServer")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ReserveAgain_SameIdentityWithDifferentContentsAtTwoHosts_RefusesSecondAfterFirstSucceeds(bool split)
    {
        await OnTwoHostsAsync(split, async (system, other, _, _) =>
        {
            // Arrange
            var first = system.Reservations(Users.ReceptionOfA);
            var roomId = await system.ARoomAsync("R-race");
            var requests = await system.RanOutAsync(roomId, Stay, Later);
            var second = requests[1] with { OperationId = requests[0].OperationId };

            // Act
            var responses = await Task.WhenAll(first.ReserveAgainAsync(requests[0]), other.ReserveAgainAsync(second));

            // Assert
            var winner = responses.Single(r => r.StatusCode == HttpStatusCode.OK);
            await responses.Single(r => r != winner).ShouldBeRefusedAsync("operation.reused");
            var made = winner == responses[0] ? requests[0] : second;
            var days = winner == responses[0] ? Stay : Later;
            await system.ShouldBeAsync(made.NewReservationId, "Pending", days);
            await (await first.ConfirmAsync(made.NewReservationId)).ShouldBeOkAsync();
            system.Clock.Advance(MoreThanTheTimeToConfirm);
            await system.ShouldBeTakenAsync(roomId, days);
            (await first.ReservationsAsync()).Total.Should().Be(3);
        });
    }

    /// <summary>T48: as above, and the first one fails after its hold while the second one waits.</summary>
    [SqlServerTheory]
    [Trait("Category", "SqlServer")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ReserveAgain_SameIdentityWhileFirstFailsAfterHoldAtTwoHosts_SecondWinsAndConfirms(bool split)
    {
        await OnTwoHostsAsync(split, async (system, other, commands, barrier) =>
        {
            // Arrange
            var first = system.Reservations(Users.ReceptionOfA);
            var roomId = await system.ARoomAsync("R-sim-fail");
            var requests = await system.RanOutAsync(roomId, Stay, Later);
            var second = requests[1] with { OperationId = requests[0].OperationId };
            (commands.FailAfter, commands.SkipRelease) = (typeof(HoldRoom), true);
            barrier.Arm();

            // Act
            var firstRequest = first.ReserveAgainAsync(requests[0]);
            await barrier.Claimed.Task.WaitAsync(TimeSpan.FromSeconds(20));
            var secondRequest = other.ReserveAgainAsync(second);
            await Task.Delay(150);
            barrier.Release.TrySetResult();
            var firstResponse = await firstRequest;
            var secondResponse = await secondRequest;

            // Assert
            firstResponse.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
            await secondResponse.ShouldBeOkAsync();
            await system.ShouldBeAsync(requests[0].ReservationId, "Pending", Stay);
            await system.ShouldBeAsync(second.NewReservationId, "Pending", Later);
            await (await other.ConfirmAsync(second.NewReservationId)).ShouldBeOkAsync();
            system.Clock.Advance(MoreThanTheTimeToConfirm);
            await system.ShouldBeTakenAsync(roomId, Later);
            await system.ShouldBeFreeAsync(roomId, Stay);
        });
    }

    /// <summary>Two hosts of Reservations on one database. The probes work on the first one.</summary>
    private static async Task OnTwoHostsAsync(
        bool split, Func<IBookingSystem, HttpClient, DispatchProbe, PauseAfterOperationClaim, Task> exercise)
    {
        await using var reservations = await SqlServerDatabase.CreateAsync(readCommittedSnapshot: true);
        var commands = new DispatchProbe();
        var barrier = new PauseAfterOperationClaim();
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
            await exercise(system, other.Client(system.Token(Module.Reservations, Users.ReceptionOfA)), commands, barrier);
        }
        else
        {
            await using var system = new MonolithSystem(Users.All, reservations.ConnectionString, commands.Use, barrier);
            await using var other = new MonolithSystem(Users.All, reservations.ConnectionString) { Clock = system.Clock };
            await exercise(system, other.Reservations(Users.ReceptionOfA), commands, barrier);
        }
    }

    [SqlServerFact]
    [Trait("Category", "SqlServer")]
    public async Task ReservationsDatabase_UpgradedFromUserOperations_MatchesEmptySchemaAndGuardsLostAnswersAcrossUpgrade()
    {
        // Arrange: create an upgraded database at the previous migration with an existing reservation and old UserOperations rows.
        await using var upgraded = await SqlServerDatabase.CreateAsync(readCommittedSnapshot: true);
        await using var fresh = await SqlServerDatabase.CreateAsync(readCommittedSnapshot: true);

        var reservationId = Guid.NewGuid();
        var roomId = Guid.NewGuid();
        var seenBeforeConfirm = Guid.NewGuid();
        var versionAfterConfirm = Guid.NewGuid();
        var oldReserveOpId = Guid.CreateVersion7();
        var oldConfirmOpId = Guid.CreateVersion7();

        await using (var preUpgrade = new ReservationsDbContext(new DbContextOptionsBuilder<ReservationsDbContext>()
            .UseSqlServer(upgraded.ConnectionString, sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", ReservationsDbContext.Schema))
            .ConfigureWarnings(w => w.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning))
            .Options))
        {
            await preUpgrade.Database.MigrateAsync("20261231175105_UserOperations");
            await preUpgrade.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO [reservations].[Reservations] ([Id], [HotelId], [RoomId], [HoldId], [ConfirmBy], [Status], [Version], [Start], [End])
                VALUES ({reservationId}, {Hotels.A}, {roomId}, {Guid.NewGuid()}, {DateTimeOffset.UtcNow.AddMinutes(15)}, 'Confirmed', {versionAfterConfirm}, {Stay.Start}, {Stay.End});
                INSERT INTO [reservations].[UserOperations] ([UserId], [OperationId], [Fingerprint], [HotelId], [State], [Version], [AcceptedAt], [ExpiresAt])
                VALUES ('user:reception-a', {oldReserveOpId}, 'legacy-reserve-fp', {Hotels.A}, 'Done', {seenBeforeConfirm}, {DateTimeOffset.UtcNow}, {DateTimeOffset.UtcNow.AddDays(7).UtcTicks});
                INSERT INTO [reservations].[UserOperations] ([UserId], [OperationId], [Fingerprint], [HotelId], [State], [Version], [AcceptedAt], [ExpiresAt])
                VALUES ('user:reception-a', {oldConfirmOpId}, 'legacy-confirm-fp', {Hotels.A}, 'Done', {versionAfterConfirm}, {DateTimeOffset.UtcNow}, {DateTimeOffset.UtcNow.AddDays(7).UtcTicks});
                """);
        }

        // Act: start the upgraded host on the upgraded database and on an empty database.
        await using var upgradedHost = new MonolithSystem(Users.All, upgraded.ConnectionString);
        await using var freshHost = new MonolithSystem(Users.All, fresh.ConnectionString);
        var reception = upgradedHost.Reservations(Users.ReceptionOfA);
        var freshReception = freshHost.Reservations(Users.ReceptionOfA);
        _ = await freshReception.ReservationsAsync();

        // Assert: tables, columns, and indexes match the empty freshly-migrated database.
        var upgradedSchema = await ReadSqlServerSchemaAsync(upgraded.ConnectionString);
        var freshSchema = await ReadSqlServerSchemaAsync(fresh.ConnectionString);
        upgradedSchema.Tables.Should().BeEquivalentTo(freshSchema.Tables);
        upgradedSchema.Tables.Should().NotContain("reservations.UserOperations").And.Contain("operations.Operations");
        upgradedSchema.Columns.Should().BeEquivalentTo(freshSchema.Columns);
        upgradedSchema.Indexes.Should().BeEquivalentTo(freshSchema.Indexes);

        // Existing reservation kept its version.
        var existing = await reception.ReservationAsync(reservationId);
        existing.Version.Should().Be(versionAfterConfirm.ToString());

        // Real pre-upgrade operations repeated across the upgrade are refused by id or seen version, never applied twice.
        await (await reception.PostAsJsonAsync("/api/reservations",
            new { reservationId, hotelId = Hotels.A, roomId, Stay.Start, Stay.End, operationId = oldReserveOpId }))
            .ShouldBeRefusedAsync("reservation.already-made");
        await (await reception.PostAsJsonAsync("/api/reservations/confirm",
            new { hotelId = Hotels.A, reservationId, version = seenBeforeConfirm, operationId = oldConfirmOpId }))
            .ShouldBeRefusedAsync("concurrency-conflict");
    }

    private static async Task RaceDifferentDaysAfterSuccessAsync(IBookingSystem system, HttpClient other, bool proposal)
    {
        var first = system.Reservations(Users.ReceptionOfA);
        var roomId = await system.ARoomAsync("R-race");
        var reservationId = proposal ? await system.AConfirmedReservationAsync(roomId, Stay) : Guid.NewGuid();
        Guid? version = proposal ? Guid.Parse((await first.ReservationAsync(reservationId)).Version) : null;
        var operationId = Guid.CreateVersion7();
        var url = proposal ? "/api/reservations/change-period" : "/api/reservations";
        var firstDays = proposal ? Later : Stay;
        var secondDays = proposal ? Latest : Later;

        // Act
        var responses = await Task.WhenAll(
            first.PostAsJsonAsync(url, BuildBody(proposal, reservationId, roomId, version, operationId, firstDays)),
            other.PostAsJsonAsync(url, BuildBody(proposal, reservationId, roomId, version, operationId, secondDays)));

        // Assert
        var succeeded = responses.Single(r => r.StatusCode == HttpStatusCode.OK);
        var refused = responses.Single(r => r != succeeded);
        await refused.ShouldBeRefusedAsync("operation.reused");
        var stored = await first.ReservationAsync(reservationId);
        var winningDays = (proposal ? stored.Proposal!.Start : stored.Start) == firstDays.Start ? firstDays : secondDays;
        var losingDays = winningDays == firstDays ? secondDays : firstDays;
        await system.ShouldBeTakenAsync(roomId, winningDays);
        await system.ShouldBeFreeAsync(roomId, losingDays);
        await (await first.ConfirmAsync(reservationId)).ShouldBeOkAsync();
        system.Clock.Advance(MoreThanTheTimeToConfirm);
        await system.ShouldBeTakenAsync(roomId, winningDays);
    }

    private static async Task RetryDifferentDaysAfterFailedHoldAsync(
        IBookingSystem system, HttpClient other, DispatchProbe commands, bool proposal)
    {
        // Arrange
        var first = system.Reservations(Users.ReceptionOfA);
        var roomId = await system.ARoomAsync("R-fail");
        var reservationId = proposal ? await system.AConfirmedReservationAsync(roomId, Stay) : Guid.NewGuid();
        Guid? version = proposal ? Guid.Parse((await first.ReservationAsync(reservationId)).Version) : null;
        var operationId = Guid.CreateVersion7();
        var url = proposal ? "/api/reservations/change-period" : "/api/reservations";
        var firstDays = proposal ? Later : Stay;
        var secondDays = proposal ? Latest : Later;
        (commands.FailAfter, commands.SkipRelease) = (typeof(HoldRoom), true);

        (await first.PostAsJsonAsync(url, BuildBody(proposal, reservationId, roomId, version, operationId, firstDays)))
            .StatusCode.Should().Be(HttpStatusCode.InternalServerError);

        // Act
        await (await other.PostAsJsonAsync(url, BuildBody(proposal, reservationId, roomId, version, operationId, secondDays)))
            .ShouldBeOkAsync();

        // Assert
        await system.ShouldBeAsync(reservationId, proposal ? "Confirmed" : "Pending", proposal ? Stay : secondDays, proposal ? secondDays : null);
        await system.ShouldBeTakenAsync(roomId, secondDays);
        await (await other.ConfirmAsync(reservationId)).ShouldBeOkAsync();
        await system.ShouldBeAsync(reservationId, "Confirmed", secondDays);
        system.Clock.Advance(MoreThanTheTimeToConfirm);
        await system.ShouldBeTakenAsync(roomId, secondDays);
        await system.ShouldBeFreeAsync(roomId, firstDays);
    }

    private static async Task RaceSimultaneousDifferentDaysWhileFirstFailsAsync(
        IBookingSystem system, HttpClient other, DispatchProbe commands, PauseAfterOperationClaim barrier, bool proposal)
    {
        // Arrange
        var first = system.Reservations(Users.ReceptionOfA);
        var roomId = await system.ARoomAsync("R-sim-fail");
        var reservationId = proposal ? await system.AConfirmedReservationAsync(roomId, Stay) : Guid.NewGuid();
        Guid? version = proposal ? Guid.Parse((await first.ReservationAsync(reservationId)).Version) : null;
        var operationId = Guid.CreateVersion7();
        var url = proposal ? "/api/reservations/change-period" : "/api/reservations";
        var firstDays = proposal ? Later : Stay;
        var secondDays = proposal ? Latest : Later;
        (commands.FailAfter, commands.SkipRelease) = (typeof(HoldRoom), true);
        barrier.Arm();

        // Act: start the first request; once it holds the Operations PK lock, start the second request at the other host,
        // then release the first so it holds firstDays and fails after its hold, rolling back its Operations claim.
        var firstRequest = first.PostAsJsonAsync(url, BuildBody(proposal, reservationId, roomId, version, operationId, firstDays));
        await barrier.Claimed.Task.WaitAsync(TimeSpan.FromSeconds(20));

        var secondRequest = other.PostAsJsonAsync(url, BuildBody(proposal, reservationId, roomId, version, operationId, secondDays));
        await Task.Delay(150);
        barrier.Release.TrySetResult();

        var firstResponse = await firstRequest;
        var secondResponse = await secondRequest;

        // Assert
        barrier.Fired.Should().Be(1, "the claim barrier must fire on the Operations INSERT");
        firstResponse.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        await secondResponse.ShouldBeOkAsync();
        await system.ShouldBeAsync(reservationId, proposal ? "Confirmed" : "Pending", proposal ? Stay : secondDays, proposal ? secondDays : null);
        await system.ShouldBeTakenAsync(roomId, secondDays);
        await (await other.ConfirmAsync(reservationId)).ShouldBeOkAsync();
        await system.ShouldBeAsync(reservationId, "Confirmed", secondDays);
        system.Clock.Advance(MoreThanTheTimeToConfirm);
        await system.ShouldBeTakenAsync(roomId, secondDays);
        await system.ShouldBeFreeAsync(roomId, firstDays);
    }

    private static async Task RaceSameReservationIdAsync(IBookingSystem system, HttpClient other)
    {
        var first = system.Reservations(Users.ReceptionOfA);
        var roomId = await system.ARoomAsync("R-dup");
        var reservationId = Guid.NewGuid();

        // Act: two different operations attempt to create the same reservation id at the same moment.
        var responses = await Task.WhenAll(
            first.PostAsJsonAsync("/api/reservations", new { reservationId, hotelId = Hotels.A, roomId, Stay.Start, Stay.End, operationId = Guid.CreateVersion7() }),
            other.PostAsJsonAsync("/api/reservations", new { reservationId, hotelId = Hotels.A, roomId, Later.Start, Later.End, operationId = Guid.CreateVersion7() }));

        // Assert: one wins with 200 and the other gets 409 reservation.already-made (never 500).
        var answers = await Task.WhenAll(responses.Select(r => r.Content.ReadAsStringAsync()));
        responses.Count(r => r.StatusCode == HttpStatusCode.OK).Should().Be(1, string.Join(" | ", answers));
        var loser = responses[0].StatusCode == HttpStatusCode.OK ? responses[1] : responses[0];
        await loser.ShouldBeRefusedAsync("reservation.already-made");
        (await first.ReservationsAsync()).Total.Should().Be(1);
    }

    private static object BuildBody(bool proposal, Guid reservationId, Guid roomId, Guid? version, Guid operationId, Days days) =>
        proposal
            ? new { hotelId = Hotels.A, reservationId, days.Start, days.End, version, operationId }
            : new { reservationId, hotelId = Hotels.A, roomId, days.Start, days.End, operationId };

    private sealed record SqlSchemaSnapshot(List<string> Tables, List<string> Columns, List<string> Indexes);

    private static async Task<SqlSchemaSnapshot> ReadSqlServerSchemaAsync(string connectionString)
    {
        var tables = new List<string>();
        var columns = new List<string>();
        var indexes = new List<string>();
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();

        await using (var cmd = connection.CreateCommand())
        {
            cmd.CommandText = "SELECT TABLE_SCHEMA + '.' + TABLE_NAME FROM INFORMATION_SCHEMA.TABLES WHERE TABLE_TYPE = 'BASE TABLE' AND TABLE_NAME <> '__EFMigrationsHistory'";
            await using var reader = await cmd.ExecuteReaderAsync();
            while (await reader.ReadAsync())
                tables.Add(reader.GetString(0));
        }

        await using (var cmd = connection.CreateCommand())
        {
            cmd.CommandText = """
                SELECT TABLE_SCHEMA + '.' + TABLE_NAME + '.' + COLUMN_NAME + ':' + DATA_TYPE + ':' + ISNULL(CAST(CHARACTER_MAXIMUM_LENGTH AS VARCHAR(20)), '') + ':' + IS_NULLABLE
                FROM INFORMATION_SCHEMA.COLUMNS
                WHERE TABLE_NAME <> '__EFMigrationsHistory'
                """;
            await using var reader = await cmd.ExecuteReaderAsync();
            while (await reader.ReadAsync())
                columns.Add(reader.GetString(0));
        }

        await using (var cmd = connection.CreateCommand())
        {
            cmd.CommandText = """
                SELECT s.name + '.' + t.name + '.' + i.name + ':' + CAST(i.is_unique AS VARCHAR(1)) + ':' +
                       STRING_AGG(c.name, ',') WITHIN GROUP (ORDER BY ic.key_ordinal)
                FROM sys.indexes i
                JOIN sys.tables t ON i.object_id = t.object_id
                JOIN sys.schemas s ON t.schema_id = s.schema_id
                JOIN sys.index_columns ic ON i.object_id = ic.object_id AND i.index_id = ic.index_id
                JOIN sys.columns c ON ic.object_id = c.object_id AND ic.column_id = c.column_id
                WHERE i.name IS NOT NULL AND t.name <> '__EFMigrationsHistory'
                GROUP BY s.name, t.name, i.name, i.is_unique
                """;
            await using var reader = await cmd.ExecuteReaderAsync();
            while (await reader.ReadAsync())
                indexes.Add(reader.GetString(0));
        }

        return new SqlSchemaSnapshot(tables, columns, indexes);
    }

    private sealed record Answer(Guid Version);

    // Cut the session from outside after the Operations claim INSERT or after the result UPDATE, before commit.
    // On SQL Server, EF Core executes INSERT/UPDATE via ExecuteReader as well as ExecuteNonQuery, so both are hooked.
    private sealed class KillConnection(string connectionString) : DbCommandInterceptor
    {
        private int _countdown;
        private int _fired;

        public int Countdown => Volatile.Read(ref _countdown);
        public int Fired => Volatile.Read(ref _fired);

        public void Reset(int countdown)
        {
            Volatile.Write(ref _countdown, countdown);
            Volatile.Write(ref _fired, 0);
        }

        public override async ValueTask<int> NonQueryExecutedAsync(DbCommand command, CommandExecutedEventData eventData,
            int result, CancellationToken cancellationToken = default)
        {
            await MaybeKillAsync(command, eventData, cancellationToken);
            return result;
        }

        public override async ValueTask<DbDataReader> ReaderExecutedAsync(DbCommand command, CommandExecutedEventData eventData,
            DbDataReader result, CancellationToken cancellationToken = default)
        {
            await MaybeKillAsync(command, eventData, cancellationToken);
            return result;
        }

        private async Task MaybeKillAsync(DbCommand command, CommandExecutedEventData eventData, CancellationToken cancellationToken)
        {
            if (eventData.Context is OperationsDbContext &&
                command.CommandText.Contains("Operations") &&
                (command.CommandText.Contains("INSERT") || command.CommandText.Contains("UPDATE")) &&
                TryTakeCountdown())
            {
                Interlocked.Increment(ref _fired);
                await using var killer = new SqlConnection(connectionString);
                await killer.OpenAsync(cancellationToken);
                await using var kill = killer.CreateCommand();
                kill.CommandText = $"KILL {((SqlConnection)command.Connection!).ServerProcessId}";
                await kill.ExecuteNonQueryAsync(cancellationToken);
            }
        }

        private bool TryTakeCountdown()
        {
            while (true)
            {
                var current = Volatile.Read(ref _countdown);
                if (current <= 0)
                    return false;
                if (Interlocked.CompareExchange(ref _countdown, current - 1, current) == current)
                    return current == 1;
            }
        }
    }

    // Simulates a lost commit acknowledgement on the raw shared DbTransaction via SqlClient's DiagnosticListener events.
    private sealed class LoseSqlCommitAcknowledgement : IDisposable, IObserver<DiagnosticListener>, IObserver<KeyValuePair<string, object?>>
    {
        private readonly string _databaseName;
        private readonly bool _failAfterCommit;
        private readonly IDisposable _allSubscription;
        private readonly List<IDisposable> _listenerSubscriptions = [];
        private int _armed;
        private int _fired;

        public LoseSqlCommitAcknowledgement(string connectionString, bool failAfterCommit)
        {
            _databaseName = new SqlConnectionStringBuilder(connectionString).InitialCatalog;
            _failAfterCommit = failAfterCommit;
            _allSubscription = DiagnosticListener.AllListeners.Subscribe(this);
        }

        public int Fired => Volatile.Read(ref _fired);

        public void Arm()
        {
            Volatile.Write(ref _fired, 0);
            Volatile.Write(ref _armed, 1);
        }

        public void OnNext(DiagnosticListener listener)
        {
            if (listener.Name == "SqlClientDiagnosticListener")
            {
                _listenerSubscriptions.Add(listener.Subscribe(this));
            }
        }

        public void OnNext(KeyValuePair<string, object?> value)
        {
            var expectedSuffix = _failAfterCommit ? "WriteTransactionCommitAfter" : "WriteTransactionCommitBefore";
            if (!value.Key.EndsWith(expectedSuffix, StringComparison.Ordinal) || Volatile.Read(ref _armed) == 0)
            {
                return;
            }

            if (ExtractDatabase(value.Value) != _databaseName)
            {
                return;
            }

            if (Interlocked.Exchange(ref _armed, 0) == 1)
            {
                Interlocked.Increment(ref _fired);
                throw new InvalidOperationException(_failAfterCommit
                    ? "Simulated lost commit acknowledgement after commit."
                    : "Simulated connection loss before commit.");
            }
        }

        private static string? ExtractDatabase(object? payload)
        {
            if (payload is null) return null;
            var type = payload.GetType();
            var connection = type.GetProperty("Connection")?.GetValue(payload) as DbConnection
                ?? (type.GetProperty("Transaction")?.GetValue(payload) as DbTransaction)?.Connection;
            return connection?.Database;
        }

        public void OnError(Exception error) { }
        public void OnCompleted() { }

        public void Dispose()
        {
            _allSubscription.Dispose();
            foreach (var sub in _listenerSubscriptions)
                sub.Dispose();
        }
    }

    // Holds the first request inside its open transaction right after claiming the Operations row.
    private sealed class PauseAfterOperationClaim : DbCommandInterceptor
    {
        private int _armed;
        private int _fired;

        public int Fired => Volatile.Read(ref _fired);
        public TaskCompletionSource Claimed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Arm() => Volatile.Write(ref _armed, 1);

        public override async ValueTask<int> NonQueryExecutedAsync(DbCommand command, CommandExecutedEventData eventData,
            int result, CancellationToken cancellationToken = default)
        {
            await MaybePauseAsync(command, eventData, cancellationToken);
            return result;
        }

        public override async ValueTask<DbDataReader> ReaderExecutedAsync(DbCommand command, CommandExecutedEventData eventData,
            DbDataReader result, CancellationToken cancellationToken = default)
        {
            await MaybePauseAsync(command, eventData, cancellationToken);
            return result;
        }

        private async Task MaybePauseAsync(DbCommand command, CommandExecutedEventData eventData, CancellationToken cancellationToken)
        {
            if (eventData.Context is OperationsDbContext &&
                command.CommandText.Contains("INSERT") &&
                Interlocked.Exchange(ref _armed, 0) == 1)
            {
                Interlocked.Increment(ref _fired);
                Claimed.TrySetResult();
                await Release.Task.WaitAsync(cancellationToken);
            }
        }
    }
}
