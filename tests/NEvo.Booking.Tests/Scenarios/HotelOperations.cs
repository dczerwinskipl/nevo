using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NEvo.Booking.Operations;
using NEvo.Booking.RoomManagement;

namespace NEvo.Booking.Tests.Scenarios;

public abstract partial class HotelScenarios
{
    private sealed record OperationAnswer(bool Replayed, string? Version);

    [Theory]
    [InlineData("")]
    [InlineData("/rename")]
    [InlineData("/delete")]
    public async Task Write_AfterAnEdit_ReplaysOnlyTheOriginalOperation(string path)
    {
        var creating = path.Length == 0;
        var deleting = path == "/delete";
        if (!creating)
            await (await ManagerOfA.AddHotelAsync(Hotels.A, "Hotel A")).ShouldBeOkAsync();
        var version = creating ? null : (await ManagerOfA.HotelsAsync()).Items.Single(h => h.HotelId == Hotels.A).Version;
        var id = Guid.CreateVersion7();
        var url = "/api/room-management/hotels" + path;
        Task<HttpResponseMessage> Send(HttpClient client, Guid operationId, string? seen, Guid target, string name = "Baltic") =>
            client.PostAsJsonAsync(url, new { hotelId = target, name, operationId, version = seen });

        (await Send(ManagerOfA, Guid.NewGuid(), version, Hotels.A)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var missing = await ManagerOfA.PostAsJsonAsync(url, new { hotelId = Hotels.A, name = "Baltic", version });
        missing.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await missing.Content.ReadAsStringAsync()).Should().Contain("operation.malformed");
        if (!creating)
        {
            (await Send(ManagerOfA, id, null, Hotels.A)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await Send(ManagerOfA, id, "bad", Hotels.A)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        }

        var denied = _system.RoomManagement(Users.Nobody);
        (await Send(denied, id, version, Hotels.A)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await Send(ManagerOfB, id, version, Hotels.A)).StatusCode.Should().Be(creating ? HttpStatusCode.Forbidden : HttpStatusCode.NotFound);

        await using var scope = _system.ServicesOf(Module.RoomManagement).CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<RoomManagementDbContext>();
        var records = db.Set<UserOperation>().Where(x => x.OperationId == id);
        (await records.AnyAsync()).Should().BeFalse();

        var response = await Send(ManagerOfA, id, version, Hotels.A);
        await response.ShouldBeOkAsync();
        var first = (await response.Content.ReadFromJsonAsync<OperationAnswer>())!;
        first.Replayed.Should().BeFalse();
        if (deleting)
        {
            first.Version.Should().BeNull();
        }
        else
        {
            first.Version.Should().NotBeNullOrEmpty().And.NotBe(version);
            (await ManagerOfA.HotelsAsync()).Items.Single(h => h.HotelId == Hotels.A).Version.Should().Be(first.Version);
            await (await ManagerOfA.RenameHotelAsync(Hotels.A, "Later Name")).ShouldBeOkAsync();
        }

        var auditBefore = (await _system.RoomManagementAuditAsync()).Count;
        var replay = await Send(ManagerOfA, id, version, Hotels.A);
        await replay.ShouldBeOkAsync();
        (await replay.Content.ReadFromJsonAsync<OperationAnswer>()).Should().Be(first with { Replayed = true });
        (await _system.RoomManagementAuditAsync()).Should().HaveCount(auditBefore);
        (await records.CountAsync()).Should().Be(1);

        (await Send(denied, id, version, Hotels.A)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await Send(ManagerOfB, id, version, Hotels.A)).StatusCode.Should().Be(creating ? HttpStatusCode.Forbidden : HttpStatusCode.NotFound);
        await (await Send(ManagerOfA, id, first.Version ?? Guid.NewGuid().ToString("N"), Hotels.A, "Different"))
            .ShouldBeRefusedAsync("operation.reused");

        var fresh = Guid.CreateVersion7();
        if (deleting)
            (await Send(ManagerOfA, fresh, version, Hotels.A)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        else
            await (await Send(ManagerOfA, fresh, version, Hotels.A))
                .ShouldBeRefusedAsync(creating ? "hotel.already-added" : "concurrency-conflict");
    }

    [Fact]
    public async Task DeleteHotel_RecreatedWithSameId_OldTokensFailAndEarlierDeletionReplayLeavesNewHotelIntact()
    {
        await (await ManagerOfA.AddHotelAsync(Hotels.A, "First")).ShouldBeOkAsync();
        var oldVersion = (await ManagerOfA.HotelsAsync()).Items.Single(h => h.HotelId == Hotels.A).Version;
        var deleteOpId = Guid.CreateVersion7();

        var deleted = await ManagerOfA.PostAsJsonAsync("/api/room-management/hotels/delete",
            new { hotelId = Hotels.A, operationId = deleteOpId, version = oldVersion });
        await deleted.ShouldBeOkAsync();
        (await deleted.Content.ReadFromJsonAsync<OperationAnswer>()).Should().Be(new OperationAnswer(false, null));

        // Replay while deleted succeeds and returns null version.
        var replayedWhileGone = await ManagerOfA.PostAsJsonAsync("/api/room-management/hotels/delete",
            new { hotelId = Hotels.A, operationId = deleteOpId, version = oldVersion });
        await replayedWhileGone.ShouldBeOkAsync();
        (await replayedWhileGone.Content.ReadFromJsonAsync<OperationAnswer>()).Should().Be(new OperationAnswer(true, null));

        // New delete or rename while deleted is 404.
        (await ManagerOfA.PostAsJsonAsync("/api/room-management/hotels/delete",
            new { hotelId = Hotels.A, operationId = Guid.CreateVersion7(), version = oldVersion })).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await ManagerOfA.PostAsJsonAsync("/api/room-management/hotels/rename",
            new { hotelId = Hotels.A, name = "Ghost", operationId = Guid.CreateVersion7(), version = oldVersion })).StatusCode.Should().Be(HttpStatusCode.NotFound);

        // Recreate with the same id: new version never equals the old one.
        await (await ManagerOfA.AddHotelAsync(Hotels.A, "Second")).ShouldBeOkAsync();
        var newVersion = (await ManagerOfA.HotelsAsync()).Items.Single(h => h.HotelId == Hotels.A).Version;
        newVersion.Should().NotBe(oldVersion);

        // Old tokens fail against the recreated hotel.
        await (await ManagerOfA.PostAsJsonAsync("/api/room-management/hotels/rename",
            new { hotelId = Hotels.A, name = "Stale", operationId = Guid.CreateVersion7(), version = oldVersion }))
            .ShouldBeRefusedAsync("concurrency-conflict");
        await (await ManagerOfA.PostAsJsonAsync("/api/room-management/hotels/delete",
            new { hotelId = Hotels.A, operationId = Guid.CreateVersion7(), version = oldVersion }))
            .ShouldBeRefusedAsync("concurrency-conflict");

        // Replaying the earlier deletion still answers done and leaves the recreated hotel intact.
        var replayedAfterRecreate = await ManagerOfA.PostAsJsonAsync("/api/room-management/hotels/delete",
            new { hotelId = Hotels.A, operationId = deleteOpId, version = oldVersion });
        await replayedAfterRecreate.ShouldBeOkAsync();
        (await replayedAfterRecreate.Content.ReadFromJsonAsync<OperationAnswer>()).Should().Be(new OperationAnswer(true, null));

        var current = (await ManagerOfA.HotelsAsync()).Items.Single(h => h.HotelId == Hotels.A);
        (current.Name, current.Version).Should().Be(("Second", newVersion));
    }

    [Fact]
    public async Task AddHotel_ChangedCreateWithSameHotelId_RefusesAndNeverUpdates()
    {
        var id = Guid.CreateVersion7();
        await (await ManagerOfA.PostAsJsonAsync("/api/room-management/hotels",
            new { hotelId = Hotels.A, name = "Chestnuts", operationId = id })).ShouldBeOkAsync();

        await (await ManagerOfA.PostAsJsonAsync("/api/room-management/hotels",
            new { hotelId = Hotels.A, name = "Maples", operationId = Guid.CreateVersion7() }))
            .ShouldBeRefusedAsync("hotel.already-added");
        await (await ManagerOfA.PostAsJsonAsync("/api/room-management/hotels",
            new { hotelId = Hotels.A, name = "Maples", operationId = id }))
            .ShouldBeRefusedAsync("operation.reused");

        (await ManagerOfA.HotelsAsync()).Items.Single(h => h.HotelId == Hotels.A).Name.Should().Be("Chestnuts");
    }

    [Fact]
    public async Task HotelChanges_NoOpAndStaleVersionWithBrokenRule_JudgesVersionBeforeBusinessRules()
    {
        await (await ManagerOfA.AddHotelAsync(Hotels.A, "Hotel A")).ShouldBeOkAsync();
        var version = (await ManagerOfA.HotelsAsync()).Items.Single(h => h.HotelId == Hotels.A).Version;

        await (await ManagerOfA.PostAsJsonAsync("/api/room-management/hotels/rename",
            new { hotelId = Hotels.A, name = "Hotel A", operationId = Guid.CreateVersion7(), version })).ShouldBeOkAsync();
        (await ManagerOfA.HotelsAsync()).Items.Single(h => h.HotelId == Hotels.A).Version.Should().Be(version);

        var stale = Guid.NewGuid().ToString("N");
        await (await ManagerOfA.PostAsJsonAsync("/api/room-management/hotels/rename",
            new { hotelId = Hotels.A, name = "Hotel A", operationId = Guid.CreateVersion7(), version = stale }))
            .ShouldBeRefusedAsync("concurrency-conflict");
        await (await ManagerOfA.PostAsJsonAsync("/api/room-management/hotels/rename",
            new { hotelId = Hotels.A, name = "", operationId = Guid.CreateVersion7(), version = stale }))
            .ShouldBeRefusedAsync("concurrency-conflict");

        await ManagerOfA.RegisteredAsync(Hotels.A, "101");
        await (await ManagerOfA.PostAsJsonAsync("/api/room-management/hotels/delete",
            new { hotelId = Hotels.A, operationId = Guid.CreateVersion7(), version = stale }))
            .ShouldBeRefusedAsync("concurrency-conflict");
    }

    [Fact]
    public async Task HotelOperations_OtherUserWithSameOperationId_IsIndependent()
    {
        var id = Guid.CreateVersion7();
        await (await ManagerOfA.PostAsJsonAsync("/api/room-management/hotels",
            new { hotelId = Hotels.A, name = "Hotel A", operationId = id })).ShouldBeOkAsync();

        var answerB = await ManagerOfB.PostAsJsonAsync("/api/room-management/hotels",
            new { hotelId = Hotels.B, name = "Hotel B", operationId = id });
        await answerB.ShouldBeOkAsync();
        (await answerB.Content.ReadFromJsonAsync<OperationAnswer>())!.Replayed.Should().BeFalse();
    }

    [Fact]
    public async Task HotelOperations_AfterExpiry_AreNeverAppliedEvenAfterCleanup()
    {
        await (await ManagerOfA.AddHotelAsync(Hotels.A, "Hotel A")).ShouldBeOkAsync();
        var version = (await ManagerOfA.HotelsAsync()).Items.Single(h => h.HotelId == Hotels.A).Version;
        var deleteOpId = Guid.CreateVersion7();
        Task<HttpResponseMessage> Delete(Guid id) => ManagerOfA.PostAsJsonAsync("/api/room-management/hotels/delete",
            new { hotelId = Hotels.A, operationId = id, version });

        await (await Delete(deleteOpId)).ShouldBeOkAsync();

        await using var scope = _system.ServicesOf(Module.RoomManagement).CreateAsyncScope();
        var services = scope.ServiceProvider;
        var rows = services.GetRequiredService<RoomManagementDbContext>().Set<UserOperation>();
        var cleanup = services.GetServices<IHostedService>().OfType<OperationCleanup<RoomManagementDbContext>>().Single();

        _system.Clock.Advance(TimeSpan.FromDays(7) + TimeSpan.FromMinutes(30));
        await (await Delete(deleteOpId)).ShouldBeRefusedAsync("operation.expired");
        await cleanup.CleanAsync(default);
        (await rows.AnyAsync()).Should().BeTrue();

        _system.Clock.Advance(TimeSpan.FromHours(1));
        await cleanup.CleanAsync(default);
        (await rows.AnyAsync()).Should().BeFalse();

        // After record removal, deleted hotel + expired operation is 404 (not found, no recorded scope).
        (await Delete(deleteOpId)).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }
}
