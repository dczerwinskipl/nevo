using System.Net.Http.Json;

namespace NEvo.Booking.Tests.Scenarios;

public sealed record FreeRoomView(Guid RoomId, Guid HotelId);

public sealed record FreeRoomList(IReadOnlyList<FreeRoomView> Items);

/// <summary>Whole days of a month far enough ahead, the last one free.</summary>
public readonly record struct Days(int From, int To)
{
    public DateOnly Start => new(2030, 3, From);

    public DateOnly End => new(2030, 3, To);
}

/// <summary>The HTTP API of Availability.</summary>
public static class AvailabilityApi
{
    public static Task<HttpResponseMessage> PlanAsync(this HttpClient client, Guid maintenanceId, Guid roomId, Days days) =>
        client.PostAsJsonAsync("/api/availability/maintenance", new { maintenanceId, roomId, start = days.Start, end = days.End });

    public static async Task<Guid> PlannedAsync(this HttpClient client, Guid roomId, Days days)
    {
        var maintenanceId = Guid.NewGuid();
        await (await client.PlanAsync(maintenanceId, roomId, days)).ShouldBeOkAsync();
        return maintenanceId;
    }

    public static Task<HttpResponseMessage> ChangeMaintenanceAsync(this HttpClient client, Guid maintenanceId, Days days) =>
        client.PostAsJsonAsync("/api/availability/maintenance/change", new { maintenanceId, start = days.Start, end = days.End });

    public static Task<HttpResponseMessage> CompleteMaintenanceAsync(this HttpClient client, Guid maintenanceId) =>
        client.PostAsJsonAsync("/api/availability/maintenance/complete", new { maintenanceId });

    public static Task<HttpResponseMessage> CancelMaintenanceAsync(this HttpClient client, Guid maintenanceId) =>
        client.PostAsJsonAsync("/api/availability/maintenance/cancel", new { maintenanceId });

    public static Task<HttpResponseMessage> GetFreeRoomsAsync(this HttpClient client, Days days, Guid? hotelId = null) =>
        client.GetAsync($"/api/availability/free-rooms?start={days.Start:yyyy-MM-dd}&end={days.End:yyyy-MM-dd}"
                        + (hotelId is null ? "" : $"&hotelId={hotelId}"));

    public static async Task<IEnumerable<Guid>> FreeRoomsAsync(this HttpClient client, Days days, Guid? hotelId = null)
    {
        var response = await client.GetFreeRoomsAsync(days, hotelId);
        await response.ShouldBeOkAsync();
        return (await response.Content.ReadFromJsonAsync<FreeRoomList>())!.Items.Select(room => room.RoomId).ToList();
    }
}
