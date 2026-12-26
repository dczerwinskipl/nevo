using System.Net.Http.Json;

namespace NEvo.Booking.Tests.Scenarios;

public sealed record ProposalView(DateOnly Start, DateOnly End, DateTimeOffset ConfirmBy);

public sealed record ReservationView(
    Guid ReservationId, Guid HotelId, Guid RoomId, string? RoomName, DateOnly Start, DateOnly End, string Status,
    DateTimeOffset? ConfirmBy, ProposalView? Proposal);

public sealed record ReservationList(IReadOnlyList<ReservationView> Items, int Total);

/// <summary>The HTTP API of Reservations.</summary>
public static class ReservationApi
{
    public static Task<HttpResponseMessage> ReserveAsync(this HttpClient client, Guid reservationId, Guid hotelId, Guid roomId, Days days) =>
        client.PostAsJsonAsync("/api/reservations", new { reservationId, hotelId, roomId, start = days.Start, end = days.End });

    public static async Task<Guid> ReservedAsync(this HttpClient client, Guid hotelId, Guid roomId, Days days)
    {
        var reservationId = Guid.NewGuid();
        await (await client.ReserveAsync(reservationId, hotelId, roomId, days)).ShouldBeOkAsync();
        return reservationId;
    }

    public static Task<HttpResponseMessage> ChangePeriodAsync(this HttpClient client, Guid reservationId, Days days) =>
        client.PostAsJsonAsync("/api/reservations/change-period", new { reservationId, start = days.Start, end = days.End });

    public static Task<HttpResponseMessage> WithdrawChangeAsync(this HttpClient client, Guid reservationId) =>
        client.PostAsJsonAsync("/api/reservations/withdraw-change", new { reservationId });

    public static Task<HttpResponseMessage> ConfirmAsync(this HttpClient client, Guid reservationId) =>
        client.PostAsJsonAsync("/api/reservations/confirm", new { reservationId });

    public static Task<HttpResponseMessage> CancelAsync(this HttpClient client, Guid reservationId) =>
        client.PostAsJsonAsync("/api/reservations/cancel", new { reservationId });

    public static Task<ReservationList> ReservationsAsync(this HttpClient client, string query = "") =>
        client.ListAsync("/api/reservations" + query);

    public static Task<ReservationList> OverdueAsync(this HttpClient client, string query = "") =>
        client.ListAsync("/api/reservations/overdue" + query);

    /// <param name="filters">More parameters, each with its ampersand.</param>
    public static Task<ReservationList> FindAsync(this HttpClient client, Guid hotelId, string view, string filters = "") =>
        client.ListAsync($"/api/reservations/find?hotelId={hotelId}&view={view}{filters}");

    public static async Task<ReservationView> ReservationAsync(this HttpClient client, Guid reservationId)
    {
        var response = await client.GetAsync($"/api/reservations/{reservationId}");
        await response.ShouldBeOkAsync();
        return (await response.Content.ReadFromJsonAsync<ReservationView>())!;
    }

    private static async Task<ReservationList> ListAsync(this HttpClient client, string address)
    {
        var response = await client.GetAsync(address);
        await response.ShouldBeOkAsync();
        return (await response.Content.ReadFromJsonAsync<ReservationList>())!;
    }
}
