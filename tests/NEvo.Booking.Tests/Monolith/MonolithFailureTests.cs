using System.Net;
using FluentAssertions;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NEvo.Booking.Availability.Contracts;
using NEvo.Booking.Reservations;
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
    public async Task AFailureAfterTheHold_RollsEverythingBack(string failure)
    {
        await using var system = Start();
        var reception = system.Reservations(Users.ReceptionOfA);
        var roomId = await system.ARoomAsync();
        (_commands.FailAfter, _commands.SkipRelease) = (typeof(HoldRoom), failure == "crash");

        (await reception.ReserveAsync(Guid.NewGuid(), Hotels.A, roomId, Stay)).StatusCode.Should().Be(HttpStatusCode.InternalServerError);

        (await reception.ReservationsAsync()).Total.Should().Be(0);
        await system.ShouldBeFreeAsync(roomId, Stay);
    }

    [Theory]
    [InlineData("error")]
    [InlineData("crash")]
    public async Task AFailureAfterTheHoldOfAChangedPeriod_RollsEverythingBack(string failure)
    {
        await using var system = Start();
        var reception = system.Reservations(Users.ReceptionOfA);
        var roomId = await system.ARoomAsync();
        var reservationId = await system.AConfirmedReservationAsync(roomId, Stay);
        (_commands.FailAfter, _commands.SkipRelease) = (typeof(HoldRoom), failure == "crash");

        (await reception.ChangePeriodAsync(reservationId, Later)).StatusCode.Should().Be(HttpStatusCode.InternalServerError);

        await system.ShouldBeAsync(reservationId, "Confirmed", Stay);
        await system.ShouldBeTakenAsync(roomId, Stay);
        await system.ShouldBeFreeAsync(roomId, Later);
    }

    /// <summary>The crash: Reservations fails after the confirmation of the claim, before the commit.</summary>
    [Fact]
    public async Task ACrashWhileConfirming_RollsTheConfirmationBack()
    {
        await using var system = Start();
        var reception = system.Reservations(Users.ReceptionOfA);
        var roomId = await system.ARoomAsync();
        var reservationId = await reception.ReservedAsync(Hotels.A, roomId, Stay);
        _commands.FailAfter = typeof(ConfirmClaim);

        (await reception.ConfirmAsync(reservationId)).StatusCode.Should().Be(HttpStatusCode.InternalServerError);

        await system.ShouldBeAsync(reservationId, "Pending", Stay);
        system.Clock.Advance(MoreThanTheTimeToConfirm);
        await system.ShouldBeFreeAsync(roomId, Stay); // still a hold, which has ended
    }

    [Fact]
    public async Task ACrashWhileConfirmingAChange_KeepsBothClaimsAsTheyWere()
    {
        await using var system = Start();
        var reception = system.Reservations(Users.ReceptionOfA);
        var roomId = await system.ARoomAsync();
        var reservationId = await system.AConfirmedReservationAsync(roomId, Stay);
        await (await reception.ChangePeriodAsync(reservationId, Later)).ShouldBeOkAsync();
        _commands.FailAfter = typeof(ConfirmClaim);

        (await reception.ConfirmAsync(reservationId)).StatusCode.Should().Be(HttpStatusCode.InternalServerError);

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
    public async Task AnEventThatFailsForAnotherReason_IsStillAnError_AndNothingIsStored(string operation)
    {
        await using var system = Start();
        var scenario = await EventRaceScenario.PrepareAsync(system, operation);
        system.Saves.FailClaims = true;

        (await scenario.OperateAsync()).StatusCode.Should().Be(HttpStatusCode.InternalServerError);

        system.Saves.FailClaims = false;
        await scenario.ShouldBeUnchangedAsync();
    }

    /// <summary>The identity host is stopped after the user has signed in there. Nobody can sign in then; that is not tested.</summary>
    [Fact]
    public async Task WithoutTheIdentityHost_ASignedInUserGoesOnWorking()
    {
        var identity = await ExampleIdentityHost.StartAsync();
        await using var system = new MonolithSystem([]) { Identity = identity };
        await identity.SetPasswordAsync("admin");
        // The first administrator has the business permissions for every hotel.
        var admin = system.ClientWith(await identity.PasswordTokenAsync("admin"));
        var roomId = await admin.RegisteredAsync(Hotels.A, "101"); // the monolith reads the keys of the identity host here

        await identity.DisposeAsync();

        var reservationId = await admin.ReservedAsync(Hotels.A, roomId, Stay);
        await (await admin.ConfirmAsync(reservationId)).ShouldBeOkAsync();
        await (await admin.ChangePeriodAsync(reservationId, Later)).ShouldBeOkAsync();
        await (await admin.ConfirmAsync(reservationId)).ShouldBeOkAsync();
        await (await admin.CancelAsync(reservationId)).ShouldBeOkAsync();
        (await admin.ReservationsAsync()).Items.Should().ContainSingle().Which.RoomName.Should().Be("101");
    }

    [Fact]
    public async Task WhileATableIsMissing_ARequestFails_AndNothingIsStored()
    {
        await using var system = Start();
        var reception = system.Reservations(Users.ReceptionOfA);
        var roomId = await system.ARoomAsync();
        await RenameAsync(system, "Reservations", "ReservationsAway");

        (await reception.ReserveAsync(Guid.NewGuid(), Hotels.A, roomId, Stay)).StatusCode.Should().Be(HttpStatusCode.InternalServerError);

        await system.ShouldBeFreeAsync(roomId, Stay);
        await RenameAsync(system, "ReservationsAway", "Reservations");
        (await reception.ReservationsAsync()).Total.Should().Be(0);
        await reception.ReservedAsync(Hotels.A, roomId, Stay);
    }

    [Fact]
    public async Task WithoutItsDatabase_TheHostDoesNotStart()
    {
        await using var system = Start(
            "Server=tcp:127.0.0.1,1;Database=none;User Id=none;Password=none;Connect Timeout=1;ConnectRetryCount=0");

        var start = () => system.Reservations(Users.ReceptionOfA);

        start.Should().Throw<SqlException>();
    }

    private static async Task RenameAsync(MonolithSystem system, string table, string to)
    {
        await using var scope = system.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<ReservationsDbContext>().Database;
#pragma warning disable EF1002 // the names are written in this file
        await database.ExecuteSqlRawAsync($"ALTER TABLE {table} RENAME TO {to}");
#pragma warning restore EF1002
    }
}
