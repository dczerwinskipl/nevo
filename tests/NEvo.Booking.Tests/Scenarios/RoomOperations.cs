using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NEvo.Booking.Operations;
using NEvo.Booking.RoomManagement;

namespace NEvo.Booking.Tests.Scenarios;

public abstract partial class RoomScenarios
{
    private sealed record OperationAnswer(bool Replayed, string? Version);

    [Theory]
    [InlineData("")]
    [InlineData("/change")]
    [InlineData("/deactivate")]
    public async Task Write_AfterAnEdit_ReplaysOnlyTheOriginalOperation(string path)
    {
        var creating = path.Length == 0;
        var roomId = creating ? Guid.NewGuid() : await ManagerOfA.RegisteredAsync(Hotels.A, "101");
        var version = creating ? null : (await ManagerOfA.RoomsAsync()).Items.Single(r => r.RoomId == roomId).Version;
        var id = Guid.CreateVersion7();
        var url = "/api/room-management/rooms" + path;
        Task<HttpResponseMessage> Send(HttpClient client, Guid operationId, string? seen, Guid target, string name = "Suite", int capacity = 3) =>
            client.PostAsJsonAsync(url, new { roomId = target, hotelId = Hotels.A, name, capacity, operationId, version = seen });

        (await Send(ManagerOfA, Guid.NewGuid(), version, roomId)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var missing = await ManagerOfA.PostAsJsonAsync(url, new { roomId, hotelId = Hotels.A, name = "Suite", capacity = 3, version });
        missing.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await missing.Content.ReadAsStringAsync()).Should().Contain("operation.malformed");
        if (!creating)
        {
            (await Send(ManagerOfA, id, null, roomId)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await Send(ManagerOfA, id, "bad", roomId)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        }

        var denied = _system.RoomManagement(Users.Nobody);
        (await Send(denied, id, version, roomId)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await Send(ManagerOfB, id, version, roomId)).StatusCode.Should().Be(creating ? HttpStatusCode.Forbidden : HttpStatusCode.NotFound);

        await using var scope = _system.ServicesOf(Module.RoomManagement).CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<RoomManagementDbContext>();
        var records = db.Set<UserOperation>().Where(x => x.OperationId == id);
        (await records.AnyAsync()).Should().BeFalse();

        var response = await Send(ManagerOfA, id, version, roomId);
        await response.ShouldBeOkAsync();
        var first = (await response.Content.ReadFromJsonAsync<OperationAnswer>())!;
        first.Replayed.Should().BeFalse();
        first.Version.Should().NotBeNullOrEmpty().And.NotBe(version);
        (await ManagerOfA.RoomsAsync()).Items.Single(r => r.RoomId == roomId).Version.Should().Be(first.Version);

        if (path != "/deactivate")
            await (await ManagerOfA.DeactivateAsync(roomId)).ShouldBeOkAsync();
        var present = (await ManagerOfA.RoomsAsync()).Items.Single(r => r.RoomId == roomId);
        var auditBefore = (await _system.RoomManagementAuditAsync()).Count;

        var replay = await Send(ManagerOfA, id, version, roomId);
        await replay.ShouldBeOkAsync();
        (await replay.Content.ReadFromJsonAsync<OperationAnswer>()).Should().Be(first with { Replayed = true });
        (await _system.RoomManagementAuditAsync()).Should().HaveCount(auditBefore);
        (await ManagerOfA.RoomsAsync()).Items.Single(r => r.RoomId == roomId).Should().Be(present);
        (await records.CountAsync()).Should().Be(1);

        (await Send(denied, id, version, roomId)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        await (await Send(ManagerOfA, id, first.Version, creating ? Guid.NewGuid() : roomId, "Other", 4))
            .ShouldBeRefusedAsync("operation.reused");

        var fresh = Guid.CreateVersion7();
        for (var i = 0; i < 2; i++)
            await (await Send(ManagerOfA, fresh, version, roomId))
                .ShouldBeRefusedAsync(creating ? "room.already-registered" : "concurrency-conflict");
    }

    [Fact]
    public async Task RegisterRoom_ChangedCreateWithSameRoomId_RefusesAndNeverUpdates()
    {
        var roomId = Guid.NewGuid();
        var id = Guid.CreateVersion7();
        await (await ManagerOfA.PostAsJsonAsync("/api/room-management/rooms",
            new { roomId, hotelId = Hotels.A, name = "Oak", capacity = 2, operationId = id })).ShouldBeOkAsync();

        await (await ManagerOfA.PostAsJsonAsync("/api/room-management/rooms",
            new { roomId, hotelId = Hotels.A, name = "Oak", capacity = 4, operationId = Guid.CreateVersion7() }))
            .ShouldBeRefusedAsync("room.already-registered");
        await (await ManagerOfA.PostAsJsonAsync("/api/room-management/rooms",
            new { roomId, hotelId = Hotels.A, name = "Oak", capacity = 4, operationId = id }))
            .ShouldBeRefusedAsync("operation.reused");

        var room = (await ManagerOfA.RoomsAsync()).Items.Single(r => r.RoomId == roomId);
        (room.Name, room.Capacity).Should().Be(("Oak", 2));
    }

    [Fact]
    public async Task ChangeRoom_NoOpAndStaleVersionWithBrokenRule_JudgesVersionBeforeBusinessRules()
    {
        var roomId = await ManagerOfA.RegisteredAsync(Hotels.A, "101");
        var version = (await ManagerOfA.RoomsAsync()).Items.Single(r => r.RoomId == roomId).Version;

        await (await ManagerOfA.PostAsJsonAsync("/api/room-management/rooms/change",
            new { roomId, name = "101", capacity = 2, operationId = Guid.CreateVersion7(), version })).ShouldBeOkAsync();
        (await ManagerOfA.RoomsAsync()).Items.Single(r => r.RoomId == roomId).Version.Should().Be(version);

        var stale = Guid.NewGuid().ToString("N");
        await (await ManagerOfA.PostAsJsonAsync("/api/room-management/rooms/change",
            new { roomId, name = "101", capacity = 2, operationId = Guid.CreateVersion7(), version = stale }))
            .ShouldBeRefusedAsync("concurrency-conflict");
        await (await ManagerOfA.PostAsJsonAsync("/api/room-management/rooms/change",
            new { roomId, name = "", capacity = 0, operationId = Guid.CreateVersion7(), version = stale }))
            .ShouldBeRefusedAsync("concurrency-conflict");

        await (await ManagerOfA.DeactivateAsync(roomId)).ShouldBeOkAsync();
        await (await ManagerOfA.PostAsJsonAsync("/api/room-management/rooms/change",
            new { roomId, name = "Suite", capacity = 3, operationId = Guid.CreateVersion7(), version }))
            .ShouldBeRefusedAsync("concurrency-conflict");
    }

    [Fact]
    public async Task RoomOperations_OtherUserWithSameOperationId_IsIndependent()
    {
        var id = Guid.CreateVersion7();
        var roomA = Guid.NewGuid();
        var roomB = Guid.NewGuid();

        await (await ManagerOfA.PostAsJsonAsync("/api/room-management/rooms",
            new { roomId = roomA, hotelId = Hotels.A, name = "A 1", capacity = 2, operationId = id })).ShouldBeOkAsync();
        var answerB = await ManagerOfB.PostAsJsonAsync("/api/room-management/rooms",
            new { roomId = roomB, hotelId = Hotels.B, name = "B 1", capacity = 2, operationId = id });
        await answerB.ShouldBeOkAsync();
        (await answerB.Content.ReadFromJsonAsync<OperationAnswer>())!.Replayed.Should().BeFalse();
    }

    [Fact]
    public async Task RoomOperations_AfterExpiry_AreNeverAppliedEvenAfterCleanup()
    {
        var operationId = Guid.CreateVersion7();
        var roomId = Guid.NewGuid();
        Task<HttpResponseMessage> Send(Guid id) => ManagerOfA.PostAsJsonAsync("/api/room-management/rooms",
            new { roomId, hotelId = Hotels.A, name = "101", capacity = 2, operationId = id });

        await (await Send(operationId)).ShouldBeOkAsync();
        var unknown = Guid.CreateVersion7();

        await using var scope = _system.ServicesOf(Module.RoomManagement).CreateAsyncScope();
        var services = scope.ServiceProvider;
        var rows = services.GetRequiredService<RoomManagementDbContext>().Set<UserOperation>();
        var cleanup = services.GetServices<IHostedService>().OfType<OperationCleanup<RoomManagementDbContext>>().Single();

        _system.Clock.Advance(TimeSpan.FromDays(7) + TimeSpan.FromMinutes(30));
        await (await Send(operationId)).ShouldBeRefusedAsync("operation.expired");
        await cleanup.CleanAsync(default);
        (await rows.AnyAsync()).Should().BeTrue();

        await (await Send(Guid.CreateVersion7(_system.Clock.GetUtcNow()))).ShouldBeRefusedAsync("room.already-registered");
        _system.Clock.Advance(TimeSpan.FromHours(1));
        await cleanup.CleanAsync(default);
        (await rows.SingleAsync()).State.Should().Be(Outcome.Refused);

        await (await Send(operationId)).ShouldBeRefusedAsync("operation.expired");
        await (await Send(unknown)).ShouldBeRefusedAsync("operation.expired");
    }

    [Fact]
    public async Task RoomOperations_FutureIdentity_AllowsWithinOneDayAndRefusesBeyondOneDayWithoutRecording()
    {
        var now = _system.Clock.GetUtcNow();
        var inside = Guid.CreateVersion7(now.AddHours(23));
        var outside = Guid.CreateVersion7(now.AddDays(1).AddMinutes(1));

        Task<HttpResponseMessage> Send(Guid operationId) => ManagerOfA.PostAsJsonAsync("/api/room-management/rooms",
            new { roomId = Guid.NewGuid(), hotelId = Hotels.A, name = "101", capacity = 2, operationId });

        var tooFar = await Send(outside);
        tooFar.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await tooFar.Content.ReadAsStringAsync()).Should().Contain("operation.malformed");

        await using var scope = _system.ServicesOf(Module.RoomManagement).CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<RoomManagementDbContext>();
        (await db.Set<UserOperation>().AnyAsync(x => x.OperationId == outside)).Should().BeFalse();

        await (await Send(inside)).ShouldBeOkAsync();
        (await db.Set<UserOperation>().AnyAsync(x => x.OperationId == inside)).Should().BeTrue();
    }

    [Fact]
    public async Task RoomOperations_UnreadableBody_Returns4xxWithoutCode()
    {
        var noBody = await ManagerOfA.PostAsync("/api/room-management/rooms", null);
        ((int)noBody.StatusCode).Should().BeInRange(400, 499);
        (await noBody.Content.ReadAsStringAsync()).Should().NotContain("nevoCode").And.NotContain("operation.malformed");

        using var badJson = new StringContent("{", System.Text.Encoding.UTF8, "application/json");
        var malformedJson = await ManagerOfA.PostAsync("/api/room-management/rooms/change", badJson);
        malformedJson.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await malformedJson.Content.ReadAsStringAsync()).Should().NotContain("nevoCode").And.NotContain("operation.malformed");
    }

    [Fact]
    public async Task RoomOperations_SameIdentityForDifferentKindOfOperation_RefusesAsReused()
    {
        var roomId = Guid.NewGuid();
        var id = Guid.CreateVersion7();

        var created = await ManagerOfA.PostAsJsonAsync("/api/room-management/rooms",
            new { roomId, hotelId = Hotels.A, name = "101", capacity = 2, operationId = id });
        await created.ShouldBeOkAsync();
        var version = (await created.Content.ReadFromJsonAsync<OperationAnswer>())!.Version;

        await (await ManagerOfA.PostAsJsonAsync("/api/room-management/rooms/change",
            new { roomId, name = "Suite", capacity = 3, operationId = id, version })).ShouldBeRefusedAsync("operation.reused");
        (await ManagerOfA.RoomsAsync()).Items.Single(r => r.RoomId == roomId).Name.Should().Be("101");
    }
}
