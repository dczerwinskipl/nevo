using System.Net;
using FluentAssertions;
using NEvo.Booking.Tests.Scenarios;
using static NEvo.Booking.Tests.Scenarios.FailureSteps;

namespace NEvo.Booking.Tests.Services;

/// <summary>A service keeps its token, so the limit of token requests of the identity host does not limit its messages.</summary>
public sealed class ServicesTokenTests
{
    [Fact]
    public async Task MoreMessagesThanTheDefaultTokenLimit_AllSucceed()
    {
        await using var system = await ServicesSystem.StartAsync(new(Users.All) { DefaultTokenRequestLimit = true });
        var reception = system.Reservations(Users.ReceptionOfA);

        // 35 rooms: each reservation and confirmation sends a message of its own, 70 in all.
        for (var room = 0; room < 35; room++)
        {
            var roomId = await system.ARoomAsync($"{100 + room}");
            var reservationId = await reception.ReservedAsync(Hotels.A, roomId, Stay);
            await (await reception.ConfirmAsync(reservationId)).ShouldBeOkAsync();
        }

        // The limit is in effect: of 60 more requests from the same address, some are refused.
        using var identity = system.Identity.Client();
        var statuses = new List<HttpStatusCode>();
        for (var request = 0; request < 60; request++)
        {
            using var content = new FormUrlEncodedContent(new Dictionary<string, string> { ["grant_type"] = "client_credentials" });
            statuses.Add((await identity.PostAsync("/connect/token", content)).StatusCode);
        }

        statuses.Should().Contain(HttpStatusCode.TooManyRequests);
    }
}
