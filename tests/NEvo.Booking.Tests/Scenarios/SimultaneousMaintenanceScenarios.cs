using System.Net;
using FluentAssertions;

namespace NEvo.Booking.Tests.Scenarios;

/// <summary>
/// T44: two changes of the same planned maintenance at the same moment. Maintenance carries no client version; when both read
/// the room together, the loser's store race is retried by the host and receives the real refusal (<c>maintenance.not-planned</c>).
/// </summary>
internal static class SimultaneousMaintenanceScenarios
{
    private const int Rounds = 6;

    public static async Task TwoChangesAtOnce_OneWinsAndOtherGetsRealRefusalAsync(IBookingSystem system, AllSaveTogether together)
    {
        var planner = system.Availability(Users.PlannerOfA);
        var days = new Days(10, 15);
        for (var round = 0; round < Rounds; round++)
        {
            var roomId = await system.ARoomAsync($"M{round}");
            var maintenanceId = await planner.PlannedAsync(roomId, days);
            together.Expect(2);

            // Act: complete and cancel the same planned maintenance at the same moment.
            var responses = await Task.WhenAll(
                planner.CompleteMaintenanceAsync(maintenanceId),
                planner.CancelMaintenanceAsync(maintenanceId));

            // Assert: one wins, the other retries and gets the real business refusal instead of concurrency-conflict.
            var bodies = await Task.WhenAll(responses.Select(r => r.Content.ReadAsStringAsync()));
            responses.Count(r => r.StatusCode == HttpStatusCode.OK).Should().Be(1, string.Join(" | ", bodies));
            var loser = responses[0].IsSuccessStatusCode ? 1 : 0;
            responses[loser].StatusCode.Should().Be(HttpStatusCode.Conflict, $"round {round}: {bodies[loser]}");
            bodies[loser].Should().Contain("maintenance.not-planned", $"round {round}");
            (await planner.FreeRoomsAsync(days)).Should().Contain(roomId);
        }
    }
}
