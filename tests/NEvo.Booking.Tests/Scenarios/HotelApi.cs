using System.Net.Http.Json;

namespace NEvo.Booking.Tests.Scenarios;

public sealed record HotelView(Guid HotelId, string Name, string Version = "");

public sealed record HotelList(IReadOnlyList<HotelView> Items, int Total);

/// <summary>The HTTP API of the hotels in RoomManagement.</summary>
public static class HotelApi
{
    public static Task<HttpResponseMessage> AddHotelAsync(this HttpClient client, Guid hotelId, string name) =>
        client.PostAsJsonAsync("/api/room-management/hotels", new { operationId = ReservationApi.NewOperation(client), hotelId, name });

    public static async Task<HttpResponseMessage> RenameHotelAsync(this HttpClient client, Guid hotelId, string name) =>
        await client.PostAsJsonAsync("/api/room-management/hotels/rename",
            new { operationId = ReservationApi.NewOperation(client), version = await HotelVersionAsync(client, hotelId), hotelId, name });

    public static async Task<HttpResponseMessage> DeleteHotelAsync(this HttpClient client, Guid hotelId) =>
        await client.PostAsJsonAsync("/api/room-management/hotels/delete",
            new { operationId = ReservationApi.NewOperation(client), version = await HotelVersionAsync(client, hotelId), hotelId });

    private static async Task<string> HotelVersionAsync(HttpClient client, Guid hotelId)
    {
        var response = await client.GetAsync("/api/room-management/hotels?take=100");
        if (!response.IsSuccessStatusCode)
            return Guid.Empty.ToString("N");
        var page = (await response.Content.ReadFromJsonAsync<HotelList>())!;
        return page.Items.SingleOrDefault(h => h.HotelId == hotelId)?.Version ?? Guid.Empty.ToString("N");
    }

    public static async Task<HotelList> HotelsAsync(this HttpClient client, string query = "")
    {
        var response = await client.GetAsync("/api/room-management/hotels" + query);
        await response.ShouldBeOkAsync();
        return (await response.Content.ReadFromJsonAsync<HotelList>())!;
    }
}
