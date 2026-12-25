using System.Net;
using FluentAssertions;

namespace NEvo.Booking.Tests.Scenarios;

/// <summary>Two receptionists reserve one room for overlapping days at the same time. Only SQL Server lets the two overlap.</summary>
internal static class SimultaneousReservationScenarios
{
    private const int Rounds = 10;

    public static async Task ExactlyOneIsConfirmedAsync(IBookingSystem system)
    {
        var reception = system.Reservations(Users.ReceptionOfA);
        for (var round = 0; round < Rounds; round++)
        {
            var roomId = await system.ARoomAsync($"{round}");
            Guid[] ids = [Guid.NewGuid(), Guid.NewGuid()];

            var responses = await Task.WhenAll(
                reception.ReserveAsync(ids[0], Hotels.A, roomId, new(10, 15)),
                reception.ReserveAsync(ids[1], Hotels.A, roomId, new(12, 17)));

            var answers = await Task.WhenAll(responses.Select(r => r.Content.ReadAsStringAsync()));
            responses.Select(r => r.StatusCode).Should().BeEquivalentTo(
                [HttpStatusCode.OK, HttpStatusCode.Conflict], $"round {round}: {string.Join(" | ", answers)}");
            var winner = responses[0].IsSuccessStatusCode ? 0 : 1;
            // The loser read the room before or after the winner had finished.
            answers[1 - winner].Should().ContainAny("room.changed-meanwhile", "room.not-available");
            await (await reception.ConfirmAsync(ids[winner])).ShouldBeOkAsync();
        }

        var stored = await reception.ReservationsAsync("?take=100");
        stored.Total.Should().Be(Rounds, "the loser of a round stores nothing");
        stored.Items.Should().OnlyContain(r => r.Status == "Confirmed");
    }
}
