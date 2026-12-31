using System.Net.Http.Json;

namespace NEvo.Booking.Tests.Scenarios;

public sealed record ProposalView(DateOnly Start, DateOnly End, DateTimeOffset ConfirmBy);

public sealed record ReservationView(
    Guid ReservationId, Guid HotelId, Guid RoomId, string? RoomName, DateOnly Start, DateOnly End, string Status,
    DateTimeOffset? ConfirmBy, ProposalView? Proposal, string Version);

public sealed record ReservationList(IReadOnlyList<ReservationView> Items, int Total);

/// <summary>The HTTP API of Reservations.</summary>
public static class ReservationApi
{
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<HttpClient, TimeProvider> Clocks = new();

    internal static HttpClient WithClock(this HttpClient client, TimeProvider clock)
    {
        Clocks.AddOrUpdate(client, clock);
        return client;
    }

    internal static Guid NewOperation(HttpClient client) =>
        Guid.CreateVersion7(Clocks.TryGetValue(client, out var clock) ? clock.GetUtcNow() : DateTimeOffset.UtcNow);

    public static Task<HttpResponseMessage> ReserveAsync(this HttpClient client, Guid reservationId, Guid hotelId, Guid roomId, Days days) =>
        client.PostAsJsonAsync("/api/reservations", new { operationId = NewOperation(client), reservationId, hotelId, roomId, start = days.Start, end = days.End });

    public static async Task<Guid> ReservedAsync(this HttpClient client, Guid hotelId, Guid roomId, Days days)
    {
        var reservationId = Guid.NewGuid();
        await (await client.ReserveAsync(reservationId, hotelId, roomId, days)).ShouldBeOkAsync();
        return reservationId;
    }

    public static async Task<HttpResponseMessage> ChangePeriodAsync(this HttpClient client, Guid reservationId, Days days) =>
        await client.PostAsJsonAsync("/api/reservations/change-period", new { operationId = NewOperation(client), version = await VersionAsync(client, reservationId), reservationId, start = days.Start, end = days.End });

    public static async Task<HttpResponseMessage> WithdrawChangeAsync(this HttpClient client, Guid reservationId) =>
        await client.PostAsJsonAsync("/api/reservations/withdraw-change", new { operationId = NewOperation(client), version = await VersionAsync(client, reservationId), reservationId });

    public static async Task<HttpResponseMessage> ConfirmAsync(this HttpClient client, Guid reservationId) =>
        await client.PostAsJsonAsync("/api/reservations/confirm", new { operationId = NewOperation(client), version = await VersionAsync(client, reservationId), reservationId });

    public static async Task<HttpResponseMessage> CancelAsync(this HttpClient client, Guid reservationId) =>
        await client.PostAsJsonAsync("/api/reservations/cancel", new { operationId = NewOperation(client), version = await VersionAsync(client, reservationId), reservationId });

    private static async Task<string> VersionAsync(HttpClient client, Guid id)
    {
        var response = await client.GetAsync($"/api/reservations/{id}");
        return response.IsSuccessStatusCode
            ? (await response.Content.ReadFromJsonAsync<ReservationView>())!.Version
            : Guid.Empty.ToString("N"); // Exercise authorization also for hidden and unknown rows.
    }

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
