using System.Net;
using System.Net.Http.Json;
using System.Text;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NEvo.Audit;
using NEvo.Booking.Hosting;
using NEvo.Messaging.Operations;
using NEvo.Transactions;

namespace NEvo.Booking.Tests.Scenarios;

public abstract partial class RoomScenarios
{
    private sealed record SavedRoomAnswer(Guid Version);

    private const string MissingRoomFieldHotel = "hotelId";
    private const string MissingRoomFieldOperation = "operationId";
    private const string MissingRoomFieldVersion = "version";

    private async Task<(Guid RoomId, Guid? Version)> PrepareRoomTargetAsync(string path)
    {
        if (path.Length == 0)
        {
            return (Guid.NewGuid(), null);
        }

        var roomId = await ManagerOfA.RegisteredAsync(Hotels.A, "101");
        var version = Guid.Parse((await ManagerOfA.RoomsAsync()).Items.Single(r => r.RoomId == roomId).Version);
        return (roomId, version);
    }

    private static Task<HttpResponseMessage> PostRoomCommandAsync(
        HttpClient client, string path, Guid hotelId, Guid roomId, Guid? version, Guid operationId, string name = "Suite", int capacity = 3)
    {
        object body = path.Length == 0
            ? new { roomId, hotelId, name, capacity, operationId }
            : path == "/change"
                ? new { hotelId, roomId, name, capacity, version, operationId }
                : new { hotelId, roomId, version, operationId };
        return client.PostAsJsonAsync("/api/room-management/rooms" + path, body);
    }

    private async Task<int> CountRoomOperationRowsAsync(Guid operationId)
    {
        await using var scope = _system.ServicesOf(Module.RoomManagement).CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        return await db.Operations.CountAsync(x => EF.Property<Guid>(x, "OperationId") == operationId);
    }

    private async Task RunRoomOperationCleanupAsync()
    {
        await using var scope = _system.ServicesOf(Module.RoomManagement).CreateAsyncScope();
        var executor = scope.ServiceProvider.GetRequiredService<ITransactionalExecutor>();
        var cutoff = _system.Clock.GetUtcNow() - TimeSpan.FromHours(1);
        var removed = await executor.ExecuteAsync<IOperationStore, int>(
            new TransactionPolicy(TransactionPropagation.RequiresNew, StoreKey: BookingDatabase.StoreKey, RetryMode: TransactionRetryMode.Disabled),
            (store, ct) => store.RemoveAsync(cutoff, 500, ct),
            CancellationToken.None);
        removed.IfLeft(error => throw error);
    }

    [Theory]
    [InlineData("", MissingRoomFieldHotel)]
    [InlineData("", MissingRoomFieldOperation)]
    [InlineData("/change", MissingRoomFieldHotel)]
    [InlineData("/change", MissingRoomFieldOperation)]
    [InlineData("/change", MissingRoomFieldVersion)]
    [InlineData("/deactivate", MissingRoomFieldHotel)]
    [InlineData("/deactivate", MissingRoomFieldOperation)]
    [InlineData("/deactivate", MissingRoomFieldVersion)]
    public async Task RoomCommand_MissingRequiredField_Returns400WithoutCode(string path, string omitted)
    {
        // Arrange
        var (roomId, version) = await PrepareRoomTargetAsync(path);
        var fields = new Dictionary<string, object?>
        {
            ["roomId"] = roomId,
            ["hotelId"] = Hotels.A,
            ["name"] = "Suite",
            ["capacity"] = 3,
            ["version"] = version ?? Guid.NewGuid(),
            ["operationId"] = Guid.CreateVersion7()
        };
        fields.Remove(omitted);

        // Act
        var response = await ManagerOfA.PostAsJsonAsync("/api/room-management/rooms" + path, fields);
        var body = await response.Content.ReadAsStringAsync();

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        body.Should().NotContain("nevoCode").And.NotContain("operation.malformed");
    }

    [Theory]
    [InlineData("/change")]
    [InlineData("/deactivate")]
    public async Task RoomCommand_InvalidVersionFormat_Returns400WithoutCode(string path)
    {
        // Arrange
        var (roomId, _) = await PrepareRoomTargetAsync(path);
        var url = "/api/room-management/rooms" + path;
        var operationId = Guid.CreateVersion7();

        // Act
        var nullVersion = await ManagerOfA.PostAsJsonAsync(url, new { hotelId = Hotels.A, roomId, name = "Suite", capacity = 3, version = (string?)null, operationId });
        var badVersion = await ManagerOfA.PostAsJsonAsync(url, new { hotelId = Hotels.A, roomId, name = "Suite", capacity = 3, version = "bad", operationId });

        // Assert
        nullVersion.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        badVersion.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await badVersion.Content.ReadAsStringAsync()).Should().NotContain("nevoCode");
    }

    [Theory]
    [InlineData("")]
    [InlineData("/change")]
    [InlineData("/deactivate")]
    public async Task RoomCommand_MalformedOperationId_Returns400WithMalformedCodeAndRecordsNothing(string path)
    {
        // Arrange
        var (roomId, version) = await PrepareRoomTargetAsync(path);
        var notV7 = Guid.NewGuid();

        // Act
        var response = await PostRoomCommandAsync(ManagerOfA, path, Hotels.A, roomId, version, notV7);
        var body = await response.Content.ReadAsStringAsync();

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        body.Should().Contain("operation.malformed");
        (await CountRoomOperationRowsAsync(notV7)).Should().Be(0);
    }

    [Theory]
    [InlineData("")]
    [InlineData("/change")]
    [InlineData("/deactivate")]
    public async Task RoomCommand_UnauthorizedForExistingAndAbsentHotel_ReturnsIdentical403BytesAndRecordsNothing(string path)
    {
        // Arrange
        var (roomId, version) = await PrepareRoomTargetAsync(path);
        var absentHotel = Guid.NewGuid();
        var existingId = Guid.CreateVersion7();
        var absentId = Guid.CreateVersion7();

        // Act
        var forExisting = await PostRoomCommandAsync(ManagerOfB, path, Hotels.A, roomId, version, existingId);
        var forAbsent = await PostRoomCommandAsync(ManagerOfB, path, absentHotel, roomId, version, absentId);
        var existingBytes = await forExisting.Content.ReadAsByteArrayAsync();
        var absentBytes = await forAbsent.Content.ReadAsByteArrayAsync();

        // Assert
        forExisting.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        forAbsent.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        absentBytes.Should().Equal(existingBytes);
        (await CountRoomOperationRowsAsync(existingId)).Should().Be(0);
        (await CountRoomOperationRowsAsync(absentId)).Should().Be(0);
    }

    [Theory]
    [InlineData("/change")]
    [InlineData("/deactivate")]
    public async Task RoomCommand_WrongHotelWithRightForNamedHotel_Returns404AndChangesNothing(string path)
    {
        // Arrange
        var (roomId, version) = await PrepareRoomTargetAsync(path);
        var before = (await ManagerOfA.RoomsAsync()).Items.Single(r => r.RoomId == roomId);
        var operationId = Guid.CreateVersion7();

        // Act
        var response = await PostRoomCommandAsync(ManagerOfB, path, Hotels.B, roomId, version, operationId);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await ManagerOfA.RoomsAsync()).Items.Single(r => r.RoomId == roomId).Should().Be(before);
        (await CountRoomOperationRowsAsync(operationId)).Should().Be(0);
    }

    [Theory]
    [InlineData("")]
    [InlineData("/change")]
    [InlineData("/deactivate")]
    public async Task RoomCommand_FirstAndReplayAfterLaterEdit_ReturnsIdenticalBytesWithoutReplayedAndWritesNoAudit(string path)
    {
        // Arrange
        var (roomId, version) = await PrepareRoomTargetAsync(path);
        var operationId = Guid.CreateVersion7();

        // Act
        var firstResponse = await PostRoomCommandAsync(ManagerOfA, path, Hotels.A, roomId, version, operationId);
        await firstResponse.ShouldBeOkAsync();
        var firstBytes = await firstResponse.Content.ReadAsByteArrayAsync();
        var firstText = Encoding.UTF8.GetString(firstBytes);
        var first = (await firstResponse.Content.ReadFromJsonAsync<SavedRoomAnswer>())!;

        if (path != "/deactivate")
        {
            await (await ManagerOfA.DeactivateAsync(roomId)).ShouldBeOkAsync();
        }

        var presentAfterEdit = (await ManagerOfA.RoomsAsync()).Items.Single(r => r.RoomId == roomId);
        var auditBefore = (await _system.RoomManagementAuditAsync()).Count;

        var replayResponse = await PostRoomCommandAsync(ManagerOfA, path, Hotels.A, roomId, version, operationId);
        await replayResponse.ShouldBeOkAsync();
        var replayBytes = await replayResponse.Content.ReadAsByteArrayAsync();

        // Assert
        firstText.Should().NotContain("replayed");
        first.Version.ToString().Should().NotBe(version?.ToString());
        if (path == "/deactivate")
        {
            first.Version.ToString().Should().Be(presentAfterEdit.Version);
        }

        replayBytes.Should().Equal(firstBytes);
        (await ManagerOfA.RoomsAsync()).Items.Single(r => r.RoomId == roomId).Should().Be(presentAfterEdit);
        (await CountRoomOperationRowsAsync(operationId)).Should().Be(1);
        (await _system.RoomManagementAuditAsync()).Should().HaveCount(auditBefore);
    }

    [Theory]
    [InlineData("")]
    [InlineData("/change")]
    [InlineData("/deactivate")]
    public async Task RoomCommand_SameIdentityWithChangedHotel_RefusesAsReusedAndKeepsOriginal(string path)
    {
        // Arrange
        var (roomId, version) = await PrepareRoomTargetAsync(path);
        var managerOfBoth = _system.RoomManagement(Users.ManagerOfBoth);
        var operationId = Guid.CreateVersion7();
        var first = await PostRoomCommandAsync(managerOfBoth, path, Hotels.A, roomId, version, operationId);
        await first.ShouldBeOkAsync();
        var firstBytes = await first.Content.ReadAsByteArrayAsync();

        // Act
        var reused = await PostRoomCommandAsync(managerOfBoth, path, Hotels.B, roomId, version, operationId);

        // Assert
        await reused.ShouldBeRefusedAsync("operation.reused");
        var replay = await PostRoomCommandAsync(managerOfBoth, path, Hotels.A, roomId, version, operationId);
        await replay.ShouldBeOkAsync();
        (await replay.Content.ReadAsByteArrayAsync()).Should().Equal(firstBytes);
    }

    [Theory]
    [InlineData("")]
    [InlineData("/change")]
    [InlineData("/deactivate")]
    public async Task RoomCommand_FreshIdentityWithStaleVersionOrExistingId_RefusesWithoutChangingState(string path)
    {
        // Arrange
        var (roomId, version) = await PrepareRoomTargetAsync(path);
        await (await PostRoomCommandAsync(ManagerOfA, path, Hotels.A, roomId, version, Guid.CreateVersion7())).ShouldBeOkAsync();
        var expectedCode = path.Length == 0 ? "room.already-registered" : "concurrency-conflict";
        var freshId = Guid.CreateVersion7();

        // Act
        var first = await PostRoomCommandAsync(ManagerOfA, path, Hotels.A, roomId, version, freshId);
        var replay = await PostRoomCommandAsync(ManagerOfA, path, Hotels.A, roomId, version, freshId);

        // Assert
        await first.ShouldBeRefusedAsync(expectedCode);
        await replay.ShouldBeRefusedAsync(expectedCode);
    }

    [Fact]
    public async Task RegisterRoom_ChangedCreateWithSameRoomId_RefusesAndNeverUpdates()
    {
        // Arrange
        var roomId = Guid.NewGuid();
        var id = Guid.CreateVersion7();
        await (await PostRoomCommandAsync(ManagerOfA, "", Hotels.A, roomId, null, id, "Oak", 2)).ShouldBeOkAsync();

        // Act & Assert
        await (await PostRoomCommandAsync(ManagerOfA, "", Hotels.A, roomId, null, Guid.CreateVersion7(), "Oak", 4))
            .ShouldBeRefusedAsync("room.already-registered");
        await (await PostRoomCommandAsync(ManagerOfA, "", Hotels.A, roomId, null, id, "Oak", 4))
            .ShouldBeRefusedAsync("operation.reused");

        var room = (await ManagerOfA.RoomsAsync()).Items.Single(r => r.RoomId == roomId);
        (room.Name, room.Capacity).Should().Be(("Oak", 2));
    }

    [Fact]
    public async Task ChangeRoom_NoOpAndStaleVersionWithBrokenRule_JudgesVersionBeforeBusinessRules()
    {
        // Arrange
        var roomId = await ManagerOfA.RegisteredAsync(Hotels.A, "101");
        var version = Guid.Parse((await ManagerOfA.RoomsAsync()).Items.Single(r => r.RoomId == roomId).Version);

        // Act & Assert: no-op with current version keeps version
        var noOp = await PostRoomCommandAsync(ManagerOfA, "/change", Hotels.A, roomId, version, Guid.CreateVersion7(), "101", 2);
        await noOp.ShouldBeOkAsync();
        (await noOp.Content.ReadFromJsonAsync<SavedRoomAnswer>())!.Version.Should().Be(version);
        (await ManagerOfA.RoomsAsync()).Items.Single(r => r.RoomId == roomId).Version.Should().Be(version.ToString());

        // Stale version on no-op and broken rule refuses as concurrency-conflict before business rules
        var stale = Guid.NewGuid();
        await (await PostRoomCommandAsync(ManagerOfA, "/change", Hotels.A, roomId, stale, Guid.CreateVersion7(), "101", 2))
            .ShouldBeRefusedAsync("concurrency-conflict");
        await (await PostRoomCommandAsync(ManagerOfA, "/change", Hotels.A, roomId, stale, Guid.CreateVersion7(), "", 0))
            .ShouldBeRefusedAsync("concurrency-conflict");

        // Stale version after deactivation refuses as concurrency-conflict before room.inactive
        await (await ManagerOfA.DeactivateAsync(roomId)).ShouldBeOkAsync();
        await (await PostRoomCommandAsync(ManagerOfA, "/change", Hotels.A, roomId, version, Guid.CreateVersion7(), "Suite", 3))
            .ShouldBeRefusedAsync("concurrency-conflict");
    }

    [Fact]
    public async Task RoomOperations_OtherUserWithSameOperationId_IsIndependent()
    {
        // Arrange
        var id = Guid.CreateVersion7();
        var roomA = Guid.NewGuid();
        var roomB = Guid.NewGuid();

        // Act
        await (await PostRoomCommandAsync(ManagerOfA, "", Hotels.A, roomA, null, id, "A 1", 2)).ShouldBeOkAsync();
        var answerB = await PostRoomCommandAsync(ManagerOfB, "", Hotels.B, roomB, null, id, "B 1", 2);

        // Assert
        await answerB.ShouldBeOkAsync();
        (await ManagerOfB.RoomsAsync()).Items.Should().ContainSingle(r => r.RoomId == roomB);
    }

    [Fact]
    public async Task RoomOperations_AfterExpiry_AreNeverAppliedEvenAfterCleanup()
    {
        // Arrange
        var operationId = Guid.CreateVersion7(_system.Clock.GetUtcNow());
        var unknown = Guid.CreateVersion7(_system.Clock.GetUtcNow());
        var roomId = Guid.NewGuid();

        await (await PostRoomCommandAsync(ManagerOfA, "", Hotels.A, roomId, null, operationId, "101", 2)).ShouldBeOkAsync();

        // Act & Assert: within grace period (7d + 30m) row stays, request is expired
        _system.Clock.Advance(TimeSpan.FromDays(7) + TimeSpan.FromMinutes(30));
        await (await PostRoomCommandAsync(ManagerOfA, "", Hotels.A, roomId, null, operationId, "101", 2))
            .ShouldBeRefusedAsync("operation.expired");
        await RunRoomOperationCleanupAsync();
        (await CountRoomOperationRowsAsync(operationId)).Should().Be(1);

        // Record a fresh refusal so cleanup can remove only the expired one
        var recentRefusalId = Guid.CreateVersion7(_system.Clock.GetUtcNow());
        await (await PostRoomCommandAsync(ManagerOfA, "", Hotels.A, roomId, null, recentRefusalId, "101", 2))
            .ShouldBeRefusedAsync("room.already-registered");

        // After grace period (+1h), expired row is pruned, recent stays, both expired and unknown old IDs refuse as operation.expired
        _system.Clock.Advance(TimeSpan.FromHours(1));
        await RunRoomOperationCleanupAsync();
        (await CountRoomOperationRowsAsync(operationId)).Should().Be(0);
        (await CountRoomOperationRowsAsync(recentRefusalId)).Should().Be(1);

        await (await PostRoomCommandAsync(ManagerOfA, "", Hotels.A, roomId, null, operationId, "101", 2))
            .ShouldBeRefusedAsync("operation.expired");
        await (await PostRoomCommandAsync(ManagerOfA, "", Hotels.A, roomId, null, unknown, "101", 2))
            .ShouldBeRefusedAsync("operation.expired");
    }

    [Fact]
    public async Task RoomOperations_FutureIdentity_AllowsWithinOneDayAndRefusesBeyondOneDayWithoutRecording()
    {
        // Arrange
        var now = _system.Clock.GetUtcNow();
        var inside = Guid.CreateVersion7(now.AddHours(23));
        var outside = Guid.CreateVersion7(now.AddDays(1).AddMinutes(1));

        // Act
        var tooFar = await PostRoomCommandAsync(ManagerOfA, "", Hotels.A, Guid.NewGuid(), null, outside, "101", 2);
        var allowed = await PostRoomCommandAsync(ManagerOfA, "", Hotels.A, Guid.NewGuid(), null, inside, "102", 2);

        // Assert
        tooFar.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await tooFar.Content.ReadAsStringAsync()).Should().Contain("operation.malformed");
        (await CountRoomOperationRowsAsync(outside)).Should().Be(0);

        await allowed.ShouldBeOkAsync();
        (await CountRoomOperationRowsAsync(inside)).Should().Be(1);
    }

    [Fact]
    public async Task RoomOperations_UnreadableBody_Returns4xxWithoutCode()
    {
        // Act
        var noBody = await ManagerOfA.PostAsync("/api/room-management/rooms", null);
        using var badJson = new StringContent("{", Encoding.UTF8, "application/json");
        var malformedJson = await ManagerOfA.PostAsync("/api/room-management/rooms/change", badJson);

        // Assert
        ((int)noBody.StatusCode).Should().BeInRange(400, 499);
        (await noBody.Content.ReadAsStringAsync()).Should().NotContain("nevoCode").And.NotContain("operation.malformed");
        malformedJson.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await malformedJson.Content.ReadAsStringAsync()).Should().NotContain("nevoCode").And.NotContain("operation.malformed");
    }

    [Fact]
    public async Task RoomOperations_SameIdentityForDifferentKindOfOperation_RefusesAsReused()
    {
        // Arrange
        var roomId = Guid.NewGuid();
        var id = Guid.CreateVersion7();
        var created = await PostRoomCommandAsync(ManagerOfA, "", Hotels.A, roomId, null, id, "101", 2);
        await created.ShouldBeOkAsync();
        var version = (await created.Content.ReadFromJsonAsync<SavedRoomAnswer>())!.Version;

        // Act
        var response = await PostRoomCommandAsync(ManagerOfA, "/change", Hotels.A, roomId, version, id, "Suite", 3);

        // Assert
        await response.ShouldBeRefusedAsync("operation.reused");
        (await ManagerOfA.RoomsAsync()).Items.Single(r => r.RoomId == roomId).Name.Should().Be("101");
    }

    [Fact]
    public async Task RoomOperations_AuditRecords_MatchAllN10OutcomesAndWriteNothingOnReplay()
    {
        // Arrange
        var roomId = Guid.NewGuid();
        var registerId = Guid.CreateVersion7(_system.Clock.GetUtcNow());
        var expiredId = Guid.CreateVersion7(_system.Clock.GetUtcNow().AddDays(-8));
        var staleRefusalId = Guid.CreateVersion7(_system.Clock.GetUtcNow());

        // Act: 1. Succeeded
        await (await PostRoomCommandAsync(ManagerOfA, "", Hotels.A, roomId, null, registerId, "101", 2)).ShouldBeOkAsync();
        var auditAfterSuccess = (await _system.RoomManagementAuditAsync()).Count;

        // 2. Replay of succeeded -> 0 new audit records (T41/T42)
        await (await PostRoomCommandAsync(ManagerOfA, "", Hotels.A, roomId, null, registerId, "101", 2)).ShouldBeOkAsync();
        (await _system.RoomManagementAuditAsync()).Should().HaveCount(auditAfterSuccess);

        // 3. Reused identity -> 1 Failed record (D-17)
        await (await PostRoomCommandAsync(ManagerOfA, "", Hotels.A, roomId, null, registerId, "Other", 2)).ShouldBeRefusedAsync("operation.reused");
        var afterReused = await _system.RoomManagementAuditAsync();
        afterReused.Should().HaveCount(auditAfterSuccess + 1);
        afterReused[^1].Outcome.Should().Be(AuditOutcome.Failed);

        // 4. Expired identity -> 1 Failed record (D-17)
        await (await PostRoomCommandAsync(ManagerOfA, "", Hotels.A, Guid.NewGuid(), null, expiredId, "102", 2)).ShouldBeRefusedAsync("operation.expired");
        var afterExpired = await _system.RoomManagementAuditAsync();
        afterExpired.Should().HaveCount(auditAfterSuccess + 2);
        afterExpired[^1].Outcome.Should().Be(AuditOutcome.Failed);

        // 5. Stale version -> 1 Failed record, replay of refusal -> 0 new audit records
        var staleVersion = Guid.NewGuid();
        await (await PostRoomCommandAsync(ManagerOfA, "/change", Hotels.A, roomId, staleVersion, staleRefusalId, "Suite", 3))
            .ShouldBeRefusedAsync("concurrency-conflict");
        var afterStale = await _system.RoomManagementAuditAsync();
        afterStale.Should().HaveCount(auditAfterSuccess + 3);
        afterStale[^1].Outcome.Should().Be(AuditOutcome.Failed);
        await (await PostRoomCommandAsync(ManagerOfA, "/change", Hotels.A, roomId, staleVersion, staleRefusalId, "Suite", 3))
            .ShouldBeRefusedAsync("concurrency-conflict");
        (await _system.RoomManagementAuditAsync()).Should().HaveCount(auditAfterSuccess + 3);

        // 6. Unknown / wrong-hotel entity (404) -> 1 Failed record (A24)
        (await PostRoomCommandAsync(ManagerOfA, "/change", Hotels.A, Guid.NewGuid(), Guid.NewGuid(), Guid.CreateVersion7(), "Ghost", 2))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);
        var afterNotFound = await _system.RoomManagementAuditAsync();
        afterNotFound.Should().HaveCount(auditAfterSuccess + 4);
        afterNotFound[^1].Outcome.Should().Be(AuditOutcome.Failed);

        // 7. Denied (403) -> 1 Denied record
        (await PostRoomCommandAsync(ManagerOfB, "/change", Hotels.A, roomId, Guid.NewGuid(), Guid.CreateVersion7(), "Denied", 2))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var afterDenied = await _system.RoomManagementAuditAsync();
        afterDenied.Should().HaveCount(auditAfterSuccess + 5);
        afterDenied[^1].Outcome.Should().Be(AuditOutcome.Denied);
    }
}
