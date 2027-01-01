using FluentAssertions;
using NEvo.Booking.Tests.Scenarios;
using NEvo.Iam.Tests;

namespace NEvo.Booking.Tests.Monolith;

public sealed class MonolithSqlServerReservationTests
{
    [SqlServerFact]
    [Trait("Category", "SqlServer")]
    public async Task ChangePeriod_OnTheMigratedTables_CanBeOverdueAndWithdrawn()
    {
        // Arrange
        await using var database = await SqlServerDatabase.CreateAsync();
        await using var system = new MonolithSystem(Users.All, database.ConnectionString);
        var reception = system.Reservations(Users.ReceptionOfA);
        var roomId = await system.ClientOf(Users.ManagerOfA).RegisteredAsync(Hotels.A, "101");
        var reservationId = await reception.ReservedAsync(Hotels.A, roomId, new(10, 15));
        await (await reception.ConfirmAsync(reservationId)).ShouldBeOkAsync();

        // Act & Assert
        (await reception.OverdueAsync()).Total.Should().Be(0);

        // Act
        await (await reception.ChangePeriodAsync(reservationId, new(20, 25))).ShouldBeOkAsync();
        system.Clock.Advance(TimeSpan.FromMinutes(16));

        // Act & Assert
        (await reception.OverdueAsync()).Items.Should().ContainSingle().Which.Proposal!.Start.Should().Be(new Days(20, 25).Start);
        await (await reception.WithdrawChangeAsync(reservationId)).ShouldBeOkAsync();
        (await reception.OverdueAsync()).Total.Should().Be(0);
        (await reception.ReservationsAsync()).Items.Should().ContainSingle().Which.Proposal.Should().BeNull();
    }

    [SqlServerFact]
    [Trait("Category", "SqlServer")]
    public async Task Find_OnTheMigratedTables_FiltersSortsAndPages()
    {
        // Arrange
        await using var database = await SqlServerDatabase.CreateAsync();
        await using var system = new MonolithSystem(Users.All, database.ConnectionString);
        var reception = system.Reservations(Users.ReceptionOfA);
        var manager = system.ClientOf(Users.ManagerOfA);
        var roomId = await manager.RegisteredAsync(Hotels.A, "101");
        var otherRoomId = await manager.RegisteredAsync(Hotels.A, "102");
        var early = await reception.ReservedAsync(Hotels.A, roomId, new(2, 4));
        var late = await reception.ReservedAsync(Hotels.A, roomId, new(10, 15));
        var other = await reception.ReservedAsync(Hotels.A, otherRoomId, new(12, 14));
        await (await reception.ConfirmAsync(late)).ShouldBeOkAsync();
        await (await reception.ChangePeriodAsync(late, new(20, 25))).ShouldBeOkAsync();

        async Task ShouldFindAsync(string view, string filters, int total, params Guid[] expected)
        {
            var found = await reception.FindAsync(Hotels.A, view, filters);
            found.Items.Select(r => r.ReservationId).Should().Equal(expected, $"{view}{filters}");
            found.Total.Should().Be(total);
        }

        // Act & Assert
        await ShouldFindAsync("Current", "", 3, early, late, other);
        await ShouldFindAsync("Current", "&skip=1&take=1", 3, late);
        await ShouldFindAsync("Current", $"&roomId={roomId}&start=2030-03-21&end=2030-03-22", 1, late);
        await ShouldFindAsync("Current", "&start=2030-03-03&end=2030-03-13", 3, early, late, other);
        await ShouldFindAsync("Waiting", "", 3, early, other, late);
        await ShouldFindAsync("Past", "", 0);
        var one = await reception.ReservationAsync(late);
        (one.RoomName, one.Proposal!.Start).Should().Be(("101", new Days(20, 25).Start));

        // Act
        system.Clock.Advance(new DateTimeOffset(2030, 3, 14, 12, 0, 0, TimeSpan.Zero) - system.Clock.GetUtcNow());

        // Assert
        await ShouldFindAsync("Current", "", 1, late);
        await ShouldFindAsync("Past", "", 2, other, early);
        await ShouldFindAsync("Past", "&skip=1&take=1", 2, early);
        await ShouldFindAsync("Waiting", "", 3, late, other, early);
    }

    [SqlServerFact]
    [Trait("Category", "SqlServer")]
    public async Task Reserve_TwoSimultaneous_ExactlyOneIsConfirmed()
    {
        // Arrange
        await using var database = await SqlServerDatabase.CreateAsync(readCommittedSnapshot: true);
        var together = new AllSaveTogether();
        await using var system = new MonolithSystem(Users.All, database.ConnectionString, interceptors: together);

        // Act & Assert
        await SimultaneousReservationScenarios.ExactlyOneIsConfirmedAsync(system, together);
    }

    [SqlServerTheory]
    [Trait("Category", "SqlServer")]
    [InlineData("withdraw")]
    [InlineData("change")]
    [InlineData("cancel")]
    public async Task Confirm_SlowWithAnotherOperation_RefusesTheOtherAndKeepsTheClaim(string secondOperation)
    {
        // Arrange
        // Row versions are what a database that EF creates has, so a reader does not wait for a writer.
        await using var database = await SqlServerDatabase.CreateAsync(readCommittedSnapshot: true);
        await using var system = new MonolithSystem(Users.All, database.ConnectionString);

        // Act & Assert
        await OverlappingReservationScenarios.DuringASlowConfirmationAsync(system, secondOperation);
    }

    // A change of a period cannot lose this race: it holds the room first, in the same transaction.
    [SqlServerTheory]
    [Trait("Category", "SqlServer")]
    [InlineData("cancel")]
    [InlineData("withdraw")]
    [InlineData("confirm")]
    public async Task Operation_WhoseEventLosesARace_RetriesAndSucceeds(string operation)
    {
        // Arrange
        await using var database = await SqlServerDatabase.CreateAsync(readCommittedSnapshot: true);
        await using var system = new MonolithSystem(Users.All, database.ConnectionString);
        var race = await EventRaceScenario.PrepareAsync(system, operation);

        // Act
        var response = await race.RunAsync();

        // Assert
        await response.ShouldBeOkAsync();
        await race.ShouldBeDoneAsync();
    }

    // RoomManagement still uses OperationRunner with a closure transaction until management-pipeline, and the transaction
    // engine never retries closures; keep the pre-retry expectation for room deactivation until row 7.
    [SqlServerFact]
    [Trait("Category", "SqlServer")]
    public async Task DeactivateRoom_WhoseEventLosesARace_IsRefusedAndSucceedsWhenRepeated()
    {
        // Arrange
        await using var database = await SqlServerDatabase.CreateAsync(readCommittedSnapshot: true);
        await using var system = new MonolithSystem(Users.All, database.ConnectionString);
        var race = await EventRaceScenario.PrepareAsync(system, "deactivate");

        // Act
        var response = await race.RunAsync();

        // Assert
        response.StatusCode.Should().Be(System.Net.HttpStatusCode.ServiceUnavailable);
        (await response.Content.ReadAsStringAsync()).Should().Contain("operation.try-again");
        await race.ShouldBeUnchangedAsync();

        // Act & Assert
        await (await race.OperateAsync()).ShouldBeOkAsync();
        await race.ShouldBeDoneAsync();
    }
}
