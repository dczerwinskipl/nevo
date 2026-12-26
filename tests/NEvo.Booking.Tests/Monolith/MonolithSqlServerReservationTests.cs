using FluentAssertions;
using NEvo.Booking.Tests.Scenarios;
using NEvo.Iam.Tests;

namespace NEvo.Booking.Tests.Monolith;

public sealed class MonolithSqlServerReservationTests
{
    [SqlServerFact]
    [Trait("Category", "SqlServer")]
    public async Task OnTheMigratedTables_APeriodIsProposed_ListedAsOverdue_AndWithdrawn()
    {
        await using var database = await SqlServerDatabase.CreateAsync();
        await using var system = new MonolithSystem(Users.All, database.ConnectionString);
        var reception = system.Reservations(Users.ReceptionOfA);
        var roomId = await system.ClientOf(Users.ManagerOfA).RegisteredAsync(Hotels.A, "101");
        var reservationId = await reception.ReservedAsync(Hotels.A, roomId, new(10, 15));
        await (await reception.ConfirmAsync(reservationId)).ShouldBeOkAsync();
        (await reception.OverdueAsync()).Total.Should().Be(0);

        await (await reception.ChangePeriodAsync(reservationId, new(20, 25))).ShouldBeOkAsync();
        system.Clock.Advance(TimeSpan.FromMinutes(16));

        (await reception.OverdueAsync()).Items.Should().ContainSingle().Which.Proposal!.Start.Should().Be(new Days(20, 25).Start);
        await (await reception.WithdrawChangeAsync(reservationId)).ShouldBeOkAsync();
        (await reception.OverdueAsync()).Total.Should().Be(0);
        (await reception.ReservationsAsync()).Items.Should().ContainSingle().Which.Proposal.Should().BeNull();
    }

    [SqlServerFact]
    [Trait("Category", "SqlServer")]
    public async Task OfTwoSimultaneousReservations_ExactlyOneIsConfirmed()
    {
        await using var database = await SqlServerDatabase.CreateAsync(readCommittedSnapshot: true);
        var together = new AllSaveTogether();
        await using var system = new MonolithSystem(Users.All, database.ConnectionString, interceptors: together);

        await SimultaneousReservationScenarios.ExactlyOneIsConfirmedAsync(system, together);
    }

    [SqlServerTheory]
    [Trait("Category", "SqlServer")]
    [InlineData("withdraw")]
    [InlineData("change")]
    [InlineData("cancel")]
    public async Task DuringASlowConfirmation_AnotherOperation_IsRefused_AndTheClaimStays(string secondOperation)
    {
        // Row versions are what a database that EF creates has, so a reader does not wait for a writer.
        await using var database = await SqlServerDatabase.CreateAsync(readCommittedSnapshot: true);
        await using var system = new MonolithSystem(Users.All, database.ConnectionString);

        await OverlappingReservationScenarios.DuringASlowConfirmationAsync(system, secondOperation);
    }

    // A change of a period cannot lose this race: it holds the room first, in the same transaction.
    [SqlServerTheory]
    [Trait("Category", "SqlServer")]
    [InlineData("deactivate", "room.changed-meanwhile")]
    [InlineData("cancel", "reservation.changed-meanwhile")]
    [InlineData("withdraw", "reservation.changed-meanwhile")]
    [InlineData("confirm", "reservation.changed-meanwhile")]
    public async Task AnOperation_WhoseEventLosesARace_IsRefused_AndSucceedsWhenRepeated(string operation, string code)
    {
        await using var database = await SqlServerDatabase.CreateAsync(readCommittedSnapshot: true);
        await using var system = new MonolithSystem(Users.All, database.ConnectionString);
        var race = await EventRaceScenario.PrepareAsync(system, operation);

        await (await race.RunAsync()).ShouldBeRefusedAsync(code);

        await race.ShouldBeUnchangedAsync();
        await (await race.OperateAsync()).ShouldBeOkAsync();
        await race.ShouldBeDoneAsync();
    }
}
