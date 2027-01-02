using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NEvo.Booking.Availability.Contracts;
using NEvo.Booking.Reservations.Persistence;
using NEvo.Booking.Tests.Scenarios;
using static NEvo.Booking.Tests.Scenarios.FailureSteps;

namespace NEvo.Booking.Tests.Monolith;

/// <summary>
/// What a failure does in one host: the modules share a transaction, so everything is rolled back.
/// <c>ServicesFailureTests</c> shows the same moments between services. A stopped Availability and a lost answer cannot happen here.
/// </summary>
public sealed class MonolithFailureTests
{
    private readonly DispatchProbe _commands = new();

    private MonolithSystem Start(string? sqlServer = null) => new(Users.All, sqlServer, _commands.Use);

    /// <summary>"crash": the release is skipped on purpose, so only the rollback can free the room.</summary>
    [Theory]
    [InlineData("error")]
    [InlineData("crash")]
    public async Task Reserve_FailureAfterTheHold_RollsEverythingBack(string failure)
    {
        // Arrange
        await using var system = Start();
        var reception = system.Reservations(Users.ReceptionOfA);
        var roomId = await system.ARoomAsync();
        (_commands.FailAfter, _commands.SkipRelease) = (typeof(HoldRoom), failure == "crash");

        // Act
        (await reception.ReserveAsync(Guid.NewGuid(), Hotels.A, roomId, Stay)).StatusCode.Should().Be(HttpStatusCode.InternalServerError);

        // Assert
        (await reception.ReservationsAsync()).Total.Should().Be(0);
        await system.ShouldBeFreeAsync(roomId, Stay);
    }

    [Theory]
    [InlineData("error")]
    [InlineData("crash")]
    public async Task ChangePeriod_FailureAfterTheHold_RollsEverythingBack(string failure)
    {
        // Arrange
        await using var system = Start();
        var reception = system.Reservations(Users.ReceptionOfA);
        var roomId = await system.ARoomAsync();
        var reservationId = await system.AConfirmedReservationAsync(roomId, Stay);
        (_commands.FailAfter, _commands.SkipRelease) = (typeof(HoldRoom), failure == "crash");

        // Act
        (await reception.ChangePeriodAsync(reservationId, Later)).StatusCode.Should().Be(HttpStatusCode.InternalServerError);

        // Assert
        await system.ShouldBeAsync(reservationId, "Confirmed", Stay);
        await system.ShouldBeTakenAsync(roomId, Stay);
        await system.ShouldBeFreeAsync(roomId, Later);
    }

    /// <summary>The crash: Reservations fails after the confirmation of the claim, before the commit.</summary>
    [Fact]
    public async Task Confirm_CrashBeforeTheCommit_RollsTheConfirmationBack()
    {
        // Arrange
        await using var system = Start();
        var reception = system.Reservations(Users.ReceptionOfA);
        var roomId = await system.ARoomAsync();
        var reservationId = await reception.ReservedAsync(Hotels.A, roomId, Stay);
        _commands.FailAfter = typeof(ConfirmClaim);

        // Act
        (await reception.ConfirmAsync(reservationId)).StatusCode.Should().Be(HttpStatusCode.InternalServerError);

        // Assert
        await system.ShouldBeAsync(reservationId, "Pending", Stay);
        system.Clock.Advance(MoreThanTheTimeToConfirm);
        await system.ShouldBeFreeAsync(roomId, Stay); // still a hold, which has ended
    }

    [Fact]
    public async Task ConfirmChange_CrashBeforeTheCommit_KeepsBothClaimsAsTheyWere()
    {
        // Arrange
        await using var system = Start();
        var reception = system.Reservations(Users.ReceptionOfA);
        var roomId = await system.ARoomAsync();
        var reservationId = await system.AConfirmedReservationAsync(roomId, Stay);
        await (await reception.ChangePeriodAsync(reservationId, Later)).ShouldBeOkAsync();
        _commands.FailAfter = typeof(ConfirmClaim);

        // Act
        (await reception.ConfirmAsync(reservationId)).StatusCode.Should().Be(HttpStatusCode.InternalServerError);

        // Assert
        await system.ShouldBeAsync(reservationId, "Confirmed", Stay, proposed: Later);
        system.Clock.Advance(MoreThanTheTimeToConfirm);
        await system.ShouldBeTakenAsync(roomId, Stay); // the old claim was not given up
        await system.ShouldBeFreeAsync(roomId, Later); // and the new one is still a hold
    }

    /// <summary>Only a lost race of an event is a refusal. Availability fails here while it handles the event.</summary>
    [Theory]
    [InlineData("deactivate")]
    [InlineData("cancel")]
    [InlineData("withdraw")]
    [InlineData("confirm")]
    public async Task Operation_EventFailingForAnotherReason_IsAnErrorAndStoresNothing(string operation)
    {
        // Arrange
        await using var system = Start();
        var scenario = await EventRaceScenario.PrepareAsync(system, operation);
        system.Saves.FailClaims = true;

        // Act
        (await scenario.OperateAsync()).StatusCode.Should().Be(HttpStatusCode.InternalServerError);

        // Assert
        system.Saves.FailClaims = false;
        await scenario.ShouldBeUnchangedAsync();
    }

    /// <summary>The identity host is stopped after the user has signed in there. Nobody can sign in then; that is not tested.</summary>
    [Fact]
    public async Task IdentityHost_StoppedAfterSignIn_SignedInUserGoesOnWorking()
    {
        // Arrange
        var identity = await ExampleIdentityHost.StartAsync();
        await using var system = new MonolithSystem([]) { Identity = identity };
        await identity.SetPasswordAsync("admin");
        // The first administrator has the business permissions for every hotel.
        var admin = system.ClientWith(await identity.PasswordTokenAsync("admin"));
        var roomId = await admin.RegisteredAsync(Hotels.A, "101"); // the monolith reads the keys of the identity host here

        // Act
        await identity.DisposeAsync();

        // Act & Assert
        var reservationId = await admin.ReservedAsync(Hotels.A, roomId, Stay);
        await (await admin.ConfirmAsync(reservationId)).ShouldBeOkAsync();
        await (await admin.ChangePeriodAsync(reservationId, Later)).ShouldBeOkAsync();
        await (await admin.ConfirmAsync(reservationId)).ShouldBeOkAsync();
        await (await admin.CancelAsync(reservationId)).ShouldBeOkAsync();
        (await admin.ReservationsAsync()).Items.Should().ContainSingle().Which.RoomName.Should().Be("101");
    }

    [Fact]
    public async Task Reserve_WithAMissingTable_FailsAndStoresNothing()
    {
        // Arrange
        await using var system = Start();
        var reception = system.Reservations(Users.ReceptionOfA);
        var roomId = await system.ARoomAsync();
        await RenameAsync(system, "Reservations", "ReservationsAway");

        // Act
        (await reception.ReserveAsync(Guid.NewGuid(), Hotels.A, roomId, Stay)).StatusCode.Should().Be(HttpStatusCode.InternalServerError);

        // Assert
        await system.ShouldBeFreeAsync(roomId, Stay);
        await RenameAsync(system, "ReservationsAway", "Reservations");
        (await reception.ReservationsAsync()).Total.Should().Be(0);
        await reception.ReservedAsync(Hotels.A, roomId, Stay);
    }

    [Fact]
    public async Task Host_WithoutItsDatabase_DoesNotStart()
    {
        // Arrange
        await using var system = Start(
            "Server=tcp:127.0.0.1,1;Database=none;User Id=none;Password=none;Connect Timeout=1;ConnectRetryCount=0");

        // Act
        var start = () => system.Reservations(Users.ReceptionOfA);

        // Assert
        start.Should().Throw<SqlException>();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Reserve_RetriedWithSameOrDifferentDaysAfterRollback_HoldsAndConfirmsStoredDays(bool sameDays)
    {
        // Arrange
        await using var system = Start();
        var reception = system.Reservations(Users.ReceptionOfA);
        var roomId = await system.ARoomAsync();
        var reservationId = Guid.NewGuid();
        var operationId = Guid.CreateVersion7();
        var targetDays = sameDays ? Stay : Later;
        (_commands.FailAfter, _commands.SkipRelease) = (typeof(HoldRoom), true);
        (await reception.PostAsJsonAsync("/api/reservations",
            new { reservationId, hotelId = Hotels.A, roomId, Stay.Start, Stay.End, operationId }))
            .StatusCode.Should().Be(HttpStatusCode.InternalServerError);

        (_commands.FailAfter, _commands.SkipRelease) = (null, false);

        // Act
        await (await reception.PostAsJsonAsync("/api/reservations",
            new { reservationId, hotelId = Hotels.A, roomId, targetDays.Start, targetDays.End, operationId }))
            .ShouldBeOkAsync();

        // Assert
        await system.ShouldBeAsync(reservationId, "Pending", targetDays);
        await system.ShouldBeTakenAsync(roomId, targetDays);
        await (await reception.ConfirmAsync(reservationId)).ShouldBeOkAsync();
        await system.ShouldBeAsync(reservationId, "Confirmed", targetDays);
        system.Clock.Advance(MoreThanTheTimeToConfirm);
        await system.ShouldBeTakenAsync(roomId, targetDays);
        if (!sameDays)
        {
            await system.ShouldBeFreeAsync(roomId, Stay);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ChangePeriod_RetriedWithSameOrDifferentDaysAfterRollback_HoldsAndConfirmsStoredDays(bool sameDays)
    {
        // Arrange
        await using var system = Start();
        var reception = system.Reservations(Users.ReceptionOfA);
        var roomId = await system.ARoomAsync();
        var reservationId = await system.AConfirmedReservationAsync(roomId, Stay);
        var version = (await reception.ReservationAsync(reservationId)).Version;
        var operationId = Guid.CreateVersion7();
        var targetDays = sameDays ? Later : new Days(26, 30);
        (_commands.FailAfter, _commands.SkipRelease) = (typeof(HoldRoom), true);
        (await reception.PostAsJsonAsync("/api/reservations/change-period",
            new { hotelId = Hotels.A, reservationId, Later.Start, Later.End, operationId, version }))
            .StatusCode.Should().Be(HttpStatusCode.InternalServerError);

        (_commands.FailAfter, _commands.SkipRelease) = (null, false);

        // Act
        await (await reception.PostAsJsonAsync("/api/reservations/change-period",
            new { hotelId = Hotels.A, reservationId, targetDays.Start, targetDays.End, operationId, version }))
            .ShouldBeOkAsync();

        // Assert
        await system.ShouldBeAsync(reservationId, "Confirmed", Stay, proposed: targetDays);
        await system.ShouldBeTakenAsync(roomId, targetDays);
        await (await reception.ConfirmAsync(reservationId)).ShouldBeOkAsync();
        await system.ShouldBeAsync(reservationId, "Confirmed", targetDays);
        await system.ShouldBecomeFreeAsync(roomId, Stay);
        system.Clock.Advance(MoreThanTheTimeToConfirm);
        await system.ShouldBeTakenAsync(roomId, targetDays);
        if (!sameDays)
        {
            await system.ShouldBeFreeAsync(roomId, Later);
        }
    }

    private static async Task RenameAsync(MonolithSystem system, string table, string to)
    {
        await using var scope = system.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<ReservationsDbContext>().Database;
#pragma warning disable EF1002 // the names are written in this file
        await database.ExecuteSqlRawAsync($"ALTER TABLE {table} RENAME TO {to}");
#pragma warning restore EF1002
    }

    [Fact]
    public async Task Cancel_StaleVersion_IsJudgedOnceWithoutHiddenRetry()
    {
        var loads = new ReservationLoadCounter();
        await using var system = new MonolithSystem(Users.All, interceptors: loads);
        await ReservationRetryScenarios.StaleVersion_IsJudgedOnceWithoutHiddenRetryAsync(system, loads);
    }

    [Fact]
    public async Task Reserve_ExhaustedConcurrencyRetries_Returns503TryAgainWithoutRecording()
    {
        var conflict = new AlwaysConcurrencyConflict();
        await using var system = new MonolithSystem(Users.All, interceptors: conflict);
        await ReservationRetryScenarios.ExhaustedConcurrencyRetries_Returns503TryAgainWithoutRecordingAsync(system, conflict);
    }

    [Fact]
    public async Task Reserve_AfterExhaustedConcurrencyRetries_SameOperationIdSucceedsWhenRetried()
    {
        var conflict = new AlwaysConcurrencyConflict();
        await using var system = new MonolithSystem(Users.All, interceptors: conflict);
        await ReservationRetryScenarios.AfterExhaustedConcurrencyRetries_SameOperationIdSucceedsWhenRetriedAsync(system, conflict);
    }
}
