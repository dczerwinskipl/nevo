using FluentAssertions;
using NEvo.Booking.Tests.Monolith;

namespace NEvo.Booking.Tests.Scenarios;

/// <summary>
/// The list of overdue stays with a clock that stands still: the cutoff, the offsets of the times and the pages. The same on both
/// database providers.
/// </summary>
internal static class OverdueListScenarios
{
    private static readonly TimeSpan TimeToConfirm = TimeSpan.FromMinutes(15);

    public static async Task BeforeTheCutoffIsEmptyAsync(MonolithSystem system)
    {
        // Arrange
        system.Clock.Freeze();
        await ReservedInArrivalOrderAsync(system, 1);
        system.Clock.Advance(TimeToConfirm - TimeSpan.FromTicks(1));

        // Act
        var overdue = await system.Reservations(Users.ReceptionOfA).OverdueAsync();

        // Assert
        overdue.Total.Should().Be(0);
        overdue.Items.Should().BeEmpty();
    }

    public static async Task AtTheCutoffHasTheReservationAsync(MonolithSystem system)
    {
        // Arrange
        system.Clock.Freeze();
        var ids = await ReservedInArrivalOrderAsync(system, 1);
        system.Clock.Advance(TimeToConfirm);

        // Act
        var overdue = await system.Reservations(Users.ReceptionOfA).OverdueAsync();

        // Assert
        overdue.Items.Select(r => r.ReservationId).Should().Equal(ids);
        overdue.Total.Should().Be(1);
    }

    /// <summary>The time is written by a clock two hours east of UTC and compared by a clock in UTC, as the same instant.</summary>
    public static async Task ComparesInstantsOfDifferentOffsetsAsync(MonolithSystem system)
    {
        // Arrange
        system.Clock.Freeze(TimeSpan.FromHours(2));
        var ids = await ReservedInArrivalOrderAsync(system, 1);
        system.Clock.Freeze(TimeSpan.Zero);
        var reception = system.Reservations(Users.ReceptionOfA);
        system.Clock.Advance(TimeToConfirm - TimeSpan.FromTicks(1));
        var before = await reception.OverdueAsync();
        system.Clock.Advance(TimeSpan.FromTicks(1));

        // Act
        var atTheCutoff = await reception.OverdueAsync();

        // Assert
        before.Total.Should().Be(0);
        atTheCutoff.Items.Select(r => r.ReservationId).Should().Equal(ids);
    }

    public static async Task PagesByArrivalAndCountsOnlyOverdueAsync(MonolithSystem system, int skip, int take, int[] expected)
    {
        // Arrange
        system.Clock.Freeze();
        var ids = await ReservedInArrivalOrderAsync(system, 3);
        system.Clock.Advance(TimeToConfirm);
        // The earliest arrival of all, which still has time: on no page and not counted.
        var manager = system.ClientOf(Users.ManagerOfA);
        var roomId = await manager.RegisteredAsync(Hotels.A, "200");
        await system.Reservations(Users.ReceptionOfA).ReservedAsync(Hotels.A, roomId, new(1, 2));

        // Act
        var page = await system.Reservations(Users.ReceptionOfA).OverdueAsync($"?skip={skip}&take={take}");

        // Assert
        page.Items.Select(r => r.ReservationId).Should().Equal(expected.Select(i => ids[i]));
        page.Total.Should().Be(3);
    }

    // Reserved in the reverse order, so that the order of the answer is not the order of writing.
    private static async Task<Guid[]> ReservedInArrivalOrderAsync(MonolithSystem system, int count)
    {
        var manager = system.ClientOf(Users.ManagerOfA);
        var ids = new Guid[count];
        for (var i = count - 1; i >= 0; i--)
        {
            var roomId = await manager.RegisteredAsync(Hotels.A, $"1{i:00}");
            ids[i] = await system.Reservations(Users.ReceptionOfA).ReservedAsync(Hotels.A, roomId, new(10 + (i * 2), 11 + (i * 2)));
        }

        return ids;
    }
}
