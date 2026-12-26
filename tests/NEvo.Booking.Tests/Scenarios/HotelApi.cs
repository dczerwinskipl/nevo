using System.Net.Http.Json;

namespace NEvo.Booking.Tests.Scenarios;

public sealed record HotelView(Guid HotelId, string Name);

public sealed record HotelList(IReadOnlyList<HotelView> Items, int Total);

/// <summary>The HTTP API of the hotels in RoomManagement.</summary>
public static class HotelApi
{
    public static Task<HttpResponseMessage> AddHotelAsync(this HttpClient client, Guid hotelId, string name) =>
        client.PostAsJsonAsync("/api/hotels", new { hotelId, name });

    public static Task<HttpResponseMessage> RenameHotelAsync(this HttpClient client, Guid hotelId, string name) =>
        client.PostAsJsonAsync("/api/hotels/rename", new { hotelId, name });

    public static Task<HttpResponseMessage> DeleteHotelAsync(this HttpClient client, Guid hotelId) =>
        client.PostAsJsonAsync("/api/hotels/delete", new { hotelId });

    public static async Task<HotelList> HotelsAsync(this HttpClient client, string query = "")
    {
        var response = await client.GetAsync("/api/hotels" + query);
        await response.ShouldBeOkAsync();
        return (await response.Content.ReadFromJsonAsync<HotelList>())!;
    }
}
