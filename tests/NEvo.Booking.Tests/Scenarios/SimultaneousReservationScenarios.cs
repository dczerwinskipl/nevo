using System.Net;
using FluentAssertions;

namespace NEvo.Booking.Tests.Scenarios;

/// <summary>
/// Two receptionists reserve one room for overlapping days at the same time. Only SQL Server lets the two overlap. In the even
/// rounds both holds are kept at their save until both have read the room; the odd rounds run as they come.
/// </summary>
internal static class SimultaneousReservationScenarios
{
    private const int Rounds = 10;

    /// <summary>
    /// Two reservations of one room for days that do not overlap do not concern each other, although they change the same room of
    /// Availability: the one that loses the race there is repeated and succeeds.
    /// </summary>
    /// <param name="together">An interceptor of the saves of Availability.</param>
    public static async Task IndependentDaysAreBothReservedAsync(IBookingSystem system, AllSaveTogether together)
    {
        var reception = system.Reservations(Users.ReceptionOfA);
        await system.AConfirmedReservationAsync(await system.ARoomAsync("first"), new(10, 15));
        var roomId = await system.ARoomAsync("shared");
        together.Expect(2);

        var responses = await Task.WhenAll(
            reception.ReserveAsync(Guid.NewGuid(), Hotels.A, roomId, new(10, 12)),
            reception.ReserveAsync(Guid.NewGuid(), Hotels.A, roomId, new(20, 22)));

        foreach (var response in responses)
        {
            await response.ShouldBeOkAsync();
        }
    }

    /// <param name="together">An interceptor of the saves of Availability.</param>
    public static async Task ExactlyOneIsConfirmedAsync(IBookingSystem system, AllSaveTogether together)
    {
        var reception = system.Reservations(Users.ReceptionOfA);
        // The first calls between hosts are slow, and the two of a round must reach their saves close to each other.
        await system.AConfirmedReservationAsync(await system.ARoomAsync("first"), new(10, 15));
        for (var round = 0; round < Rounds; round++)
        {
            var roomId = await system.ARoomAsync($"{round}");
            Guid[] ids = [Guid.NewGuid(), Guid.NewGuid()];
            var forced = round % 2 == 0;
            if (forced)
            {
                together.Expect(2);
            }

            var responses = await Task.WhenAll(
                reception.ReserveAsync(ids[0], Hotels.A, roomId, new(10, 15)),
                reception.ReserveAsync(ids[1], Hotels.A, roomId, new(12, 17)));

            var answers = await Task.WhenAll(responses.Select(r => r.Content.ReadAsStringAsync()));
            responses.Count(r => r.StatusCode == HttpStatusCode.OK).Should().Be(1, string.Join(" | ", answers));
            var winner = responses[0].IsSuccessStatusCode ? 0 : 1;
            // D-6 / T49: the host retries lost store races automatically, so the loser receives the real refusal.
            responses[1 - winner].StatusCode.Should().Be(HttpStatusCode.Conflict, $"round {round}: {answers[1 - winner]}");
            answers[1 - winner].Should().Contain("room.not-available", $"round {round}");
            await (await reception.ConfirmAsync(ids[winner])).ShouldBeOkAsync();
        }

        var stored = await reception.ReservationsAsync("?take=100");
        stored.Total.Should().Be(Rounds + 1, "the loser of a round stores nothing");
        stored.Items.Should().OnlyContain(r => r.Status == "Confirmed");
    }
}
