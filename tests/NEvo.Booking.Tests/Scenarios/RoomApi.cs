using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;

namespace NEvo.Booking.Tests.Scenarios;

public sealed record RoomView(Guid RoomId, Guid HotelId, string Name, int Capacity, string Status, string Version = "");

public sealed record RoomList(IReadOnlyList<RoomView> Items, int Total);

/// <summary>The HTTP API of RoomManagement.</summary>
public static class RoomApi
{
    public static Task<HttpResponseMessage> RegisterAsync(this HttpClient client, Guid roomId, Guid hotelId, string name, int capacity = 2) =>
        client.PostAsJsonAsync("/api/room-management/rooms", new { operationId = ReservationApi.NewOperation(client), roomId, hotelId, name, capacity });

    public static async Task<Guid> RegisteredAsync(this HttpClient client, Guid hotelId, string name)
    {
        var roomId = Guid.NewGuid();
        await (await client.RegisterAsync(roomId, hotelId, name)).ShouldBeOkAsync();
        return roomId;
    }

    public static async Task<HttpResponseMessage> ChangeAsync(this HttpClient client, Guid roomId, string name, int capacity = 2) =>
        await client.PostAsJsonAsync("/api/room-management/rooms/change",
            new { operationId = ReservationApi.NewOperation(client), version = await RoomVersionAsync(client, roomId), roomId, name, capacity });

    public static async Task<HttpResponseMessage> DeactivateAsync(this HttpClient client, Guid roomId) =>
        await client.PostAsJsonAsync("/api/room-management/rooms/deactivate",
            new { operationId = ReservationApi.NewOperation(client), version = await RoomVersionAsync(client, roomId), roomId });

    private static async Task<string> RoomVersionAsync(HttpClient client, Guid roomId)
    {
        var response = await client.GetAsync("/api/room-management/rooms?take=100");
        if (!response.IsSuccessStatusCode)
            return Guid.Empty.ToString("N");
        var page = (await response.Content.ReadFromJsonAsync<RoomList>())!;
        return page.Items.SingleOrDefault(r => r.RoomId == roomId)?.Version ?? Guid.Empty.ToString("N");
    }

    public static async Task<RoomList> RoomsAsync(this HttpClient client, string query = "")
    {
        var response = await client.GetAsync("/api/room-management/rooms" + query);
        await response.ShouldBeOkAsync();
        return (await response.Content.ReadFromJsonAsync<RoomList>())!;
    }

    public static async Task ShouldBeOkAsync(this HttpResponseMessage response) =>
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());

    /// <summary>The text of a problem answer.</summary>
    public static async Task<string> ProblemDetailAsync(this HttpResponseMessage response) =>
        JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.GetProperty("detail").GetString()!;

    public static async Task ShouldBeRefusedAsync(this HttpResponseMessage response, string code)
    {
        var body = await response.Content.ReadAsStringAsync();
        response.StatusCode.Should().Be(HttpStatusCode.Conflict, body);
        JsonDocument.Parse(body).RootElement.GetProperty("nevoCode").GetString().Should().Be(code);
    }
}
