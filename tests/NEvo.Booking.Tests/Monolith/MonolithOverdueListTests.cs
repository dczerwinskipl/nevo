using FluentAssertions;
using NEvo.Booking.Tests.Scenarios;
using NEvo.Iam.Tests;

namespace NEvo.Booking.Tests.Monolith;

public sealed class MonolithOverdueListTests
{
    [Fact]
    public async Task Overdue_BeforeTheTimeToConfirmIsOver_IsEmpty()
    {
        await using var system = new MonolithSystem(Users.All);
        await OverdueListScenarios.BeforeTheCutoffIsEmptyAsync(system);
    }

    [Fact]
    public async Task Overdue_WhenTheTimeToConfirmIsOver_HasTheReservation()
    {
        await using var system = new MonolithSystem(Users.All);
        await OverdueListScenarios.AtTheCutoffHasTheReservationAsync(system);
    }

    [Fact]
    public async Task Overdue_TimeWrittenInAnotherOffset_ComparesTheInstant()
    {
        await using var system = new MonolithSystem(Users.All);
        await OverdueListScenarios.ComparesInstantsOfDifferentOffsetsAsync(system);
    }

    [Theory]
    [InlineData(0, 2, new[] { 0, 1 })]
    [InlineData(2, 2, new[] { 2 })]
    [InlineData(3, 2, new int[0])]
    public async Task Overdue_APage_HasItByArrivalAndCountsOnlyOverdue(int skip, int take, int[] expected)
    {
        await using var system = new MonolithSystem(Users.All);
        await OverdueListScenarios.PagesByArrivalAndCountsOnlyOverdueAsync(system, skip, take, expected);
    }

    [Fact]
    public async Task Overdue_APage_IsFilteredAndLimitedByTheDatabase()
    {
        // Arrange
        var reads = new ReadProbe();
        await using var system = new MonolithSystem(Users.All, interceptors: reads);
        system.CreateClient();
        reads.Clear();

        // Act
        await system.Reservations(Users.ReceptionOfA).OverdueAsync("?skip=1&take=2");

        // Assert
        reads.OfReservationRows().Should().ContainSingle()
            .Which.Should().Contain("ConfirmBy").And.Contain("LIMIT").And.Contain("OFFSET");
    }

    [SqlServerFact]
    [Trait("Category", "SqlServer")]
    public async Task Overdue_BeforeTheTimeToConfirmIsOverOnSqlServer_IsEmpty()
    {
        await using var database = await SqlServerDatabase.CreateAsync();
        await using var system = new MonolithSystem(Users.All, database.ConnectionString);
        await OverdueListScenarios.BeforeTheCutoffIsEmptyAsync(system);
    }

    [SqlServerFact]
    [Trait("Category", "SqlServer")]
    public async Task Overdue_WhenTheTimeToConfirmIsOverOnSqlServer_HasTheReservation()
    {
        await using var database = await SqlServerDatabase.CreateAsync();
        await using var system = new MonolithSystem(Users.All, database.ConnectionString);
        await OverdueListScenarios.AtTheCutoffHasTheReservationAsync(system);
    }

    [SqlServerFact]
    [Trait("Category", "SqlServer")]
    public async Task Overdue_TimeWrittenInAnotherOffsetOnSqlServer_ComparesTheInstant()
    {
        await using var database = await SqlServerDatabase.CreateAsync();
        await using var system = new MonolithSystem(Users.All, database.ConnectionString);
        await OverdueListScenarios.ComparesInstantsOfDifferentOffsetsAsync(system);
    }

    [SqlServerTheory]
    [Trait("Category", "SqlServer")]
    [InlineData(0, 2, new[] { 0, 1 })]
    [InlineData(2, 2, new[] { 2 })]
    [InlineData(3, 2, new int[0])]
    public async Task Overdue_APageOnSqlServer_HasItByArrivalAndCountsOnlyOverdue(int skip, int take, int[] expected)
    {
        await using var database = await SqlServerDatabase.CreateAsync();
        await using var system = new MonolithSystem(Users.All, database.ConnectionString);
        await OverdueListScenarios.PagesByArrivalAndCountsOnlyOverdueAsync(system, skip, take, expected);
    }

    [SqlServerFact]
    [Trait("Category", "SqlServer")]
    public async Task Overdue_APageOnSqlServer_IsFilteredAndLimitedByTheDatabase()
    {
        // Arrange
        await using var database = await SqlServerDatabase.CreateAsync();
        var reads = new ReadProbe();
        await using var system = new MonolithSystem(Users.All, database.ConnectionString, interceptors: reads);
        system.CreateClient();
        reads.Clear();

        // Act
        await system.Reservations(Users.ReceptionOfA).OverdueAsync("?skip=1&take=2");

        // Assert
        reads.OfReservationRows().Should().ContainSingle()
            .Which.Should().Contain("ConfirmBy").And.Contain("OFFSET").And.Contain("FETCH NEXT");
    }
}
