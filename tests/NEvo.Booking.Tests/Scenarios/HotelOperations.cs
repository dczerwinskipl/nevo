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

public abstract partial class HotelScenarios
{
    private sealed record SavedHotelAnswer(Guid Version);

    private const string MissingHotelFieldHotel = "hotelId";
    private const string MissingHotelFieldOperation = "operationId";
    private const string MissingHotelFieldVersion = "version";

    private async Task<Guid?> PrepareHotelTargetAsync(string path)
    {
        if (path.Length == 0)
        {
            return null;
        }

        await (await ManagerOfA.AddHotelAsync(Hotels.A, "Hotel A")).ShouldBeOkAsync();
        return Guid.Parse((await ManagerOfA.HotelsAsync()).Items.Single(h => h.HotelId == Hotels.A).Version);
    }

    private static Task<HttpResponseMessage> PostHotelCommandAsync(
        HttpClient client, string path, Guid hotelId, Guid? version, Guid operationId, string name = "Baltic")
    {
        object body = path.Length == 0
            ? new { hotelId, name, operationId }
            : path == "/rename"
                ? new { hotelId, name, version, operationId }
                : new { hotelId, version, operationId };
        return client.PostAsJsonAsync("/api/room-management/hotels" + path, body);
    }

    private async Task<int> CountHotelOperationRowsAsync(Guid operationId)
    {
        await using var scope = _system.ServicesOf(Module.RoomManagement).CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        return await db.Operations.CountAsync(x => EF.Property<Guid>(x, "OperationId") == operationId);
    }

    private async Task RunHotelOperationCleanupAsync()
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
    [InlineData("", MissingHotelFieldHotel)]
    [InlineData("", MissingHotelFieldOperation)]
    [InlineData("/rename", MissingHotelFieldHotel)]
    [InlineData("/rename", MissingHotelFieldOperation)]
    [InlineData("/rename", MissingHotelFieldVersion)]
    [InlineData("/delete", MissingHotelFieldHotel)]
    [InlineData("/delete", MissingHotelFieldOperation)]
    [InlineData("/delete", MissingHotelFieldVersion)]
    public async Task HotelCommand_MissingRequiredField_Returns400WithoutCode(string path, string omitted)
    {
        // Arrange
        var version = await PrepareHotelTargetAsync(path);
        var fields = new Dictionary<string, object?>
        {
            ["hotelId"] = Hotels.A,
            ["name"] = "Baltic",
            ["version"] = version ?? Guid.NewGuid(),
            ["operationId"] = Guid.CreateVersion7()
        };
        fields.Remove(omitted);

        // Act
        var response = await ManagerOfA.PostAsJsonAsync("/api/room-management/hotels" + path, fields);
        var body = await response.Content.ReadAsStringAsync();

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        body.Should().NotContain("nevoCode").And.NotContain("operation.malformed");
    }

    [Theory]
    [InlineData("/rename")]
    [InlineData("/delete")]
    public async Task HotelCommand_InvalidVersionFormat_Returns400WithoutCode(string path)
    {
        // Arrange
        await PrepareHotelTargetAsync(path);
        var url = "/api/room-management/hotels" + path;
        var operationId = Guid.CreateVersion7();

        // Act
        var nullVersion = await ManagerOfA.PostAsJsonAsync(url, new { hotelId = Hotels.A, name = "Baltic", version = (string?)null, operationId });
        var badVersion = await ManagerOfA.PostAsJsonAsync(url, new { hotelId = Hotels.A, name = "Baltic", version = "bad", operationId });

        // Assert
        nullVersion.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        badVersion.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await badVersion.Content.ReadAsStringAsync()).Should().NotContain("nevoCode");
    }

    [Theory]
    [InlineData("")]
    [InlineData("/rename")]
    [InlineData("/delete")]
    public async Task HotelCommand_MalformedOperationId_Returns400WithMalformedCodeAndRecordsNothing(string path)
    {
        // Arrange
        var version = await PrepareHotelTargetAsync(path);
        var notV7 = Guid.NewGuid();

        // Act
        var response = await PostHotelCommandAsync(ManagerOfA, path, Hotels.A, version, notV7);
        var body = await response.Content.ReadAsStringAsync();

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        body.Should().Contain("operation.malformed");
        (await CountHotelOperationRowsAsync(notV7)).Should().Be(0);
    }

    [Theory]
    [InlineData("")]
    [InlineData("/rename")]
    [InlineData("/delete")]
    public async Task HotelCommand_UnauthorizedForExistingAndAbsentHotel_ReturnsIdentical403BytesAndRecordsNothing(string path)
    {
        // Arrange
        var version = await PrepareHotelTargetAsync(path);
        var absentHotel = Guid.NewGuid();
        var existingId = Guid.CreateVersion7();
        var absentId = Guid.CreateVersion7();

        // Act
        var forExisting = await PostHotelCommandAsync(ManagerOfB, path, Hotels.A, version, existingId);
        var forAbsent = await PostHotelCommandAsync(ManagerOfB, path, absentHotel, version, absentId);
        var existingBytes = await forExisting.Content.ReadAsByteArrayAsync();
        var absentBytes = await forAbsent.Content.ReadAsByteArrayAsync();

        // Assert
        forExisting.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        forAbsent.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        absentBytes.Should().Equal(existingBytes);
        (await CountHotelOperationRowsAsync(existingId)).Should().Be(0);
        (await CountHotelOperationRowsAsync(absentId)).Should().Be(0);
    }

    [Theory]
    [InlineData("")]
    [InlineData("/rename")]
    [InlineData("/delete")]
    public async Task HotelCommand_FirstAndReplayAfterLaterEdit_ReturnsIdenticalBytesWithoutReplayedAndWritesNoAudit(string path)
    {
        // Arrange
        var deleting = path == "/delete";
        var version = await PrepareHotelTargetAsync(path);
        var operationId = Guid.CreateVersion7();

        // Act
        var firstResponse = await PostHotelCommandAsync(ManagerOfA, path, Hotels.A, version, operationId);
        await firstResponse.ShouldBeOkAsync();
        var firstBytes = await firstResponse.Content.ReadAsByteArrayAsync();
        var firstText = Encoding.UTF8.GetString(firstBytes);

        if (!deleting)
        {
            var first = (await firstResponse.Content.ReadFromJsonAsync<SavedHotelAnswer>())!;
            first.Version.ToString().Should().NotBe(version?.ToString());
            (await ManagerOfA.HotelsAsync()).Items.Single(h => h.HotelId == Hotels.A).Version.Should().Be(first.Version.ToString());
            await (await ManagerOfA.RenameHotelAsync(Hotels.A, "Later Name")).ShouldBeOkAsync();
        }
        else
        {
            firstText.Should().NotContain("version").And.NotContain("replayed");
        }

        var auditBefore = (await _system.RoomManagementAuditAsync()).Count;
        var replayResponse = await PostHotelCommandAsync(ManagerOfA, path, Hotels.A, version, operationId);
        await replayResponse.ShouldBeOkAsync();
        var replayBytes = await replayResponse.Content.ReadAsByteArrayAsync();

        // Assert
        firstText.Should().NotContain("replayed");
        replayBytes.Should().Equal(firstBytes);
        (await CountHotelOperationRowsAsync(operationId)).Should().Be(1);
        (await _system.RoomManagementAuditAsync()).Should().HaveCount(auditBefore);
    }

    [Theory]
    [InlineData("")]
    [InlineData("/rename")]
    [InlineData("/delete")]
    public async Task HotelCommand_SameIdentityWithChangedHotel_RefusesAsReusedAndKeepsOriginal(string path)
    {
        // Arrange
        var version = await PrepareHotelTargetAsync(path);
        var both = _system.RoomManagement(ManagerOfAAndB);
        var operationId = Guid.CreateVersion7();
        var first = await PostHotelCommandAsync(both, path, Hotels.A, version, operationId);
        await first.ShouldBeOkAsync();
        var firstBytes = await first.Content.ReadAsByteArrayAsync();

        // Act
        var reused = await PostHotelCommandAsync(both, path, Hotels.B, version, operationId);

        // Assert
        await reused.ShouldBeRefusedAsync("operation.reused");
        var replay = await PostHotelCommandAsync(both, path, Hotels.A, version, operationId);
        await replay.ShouldBeOkAsync();
        (await replay.Content.ReadAsByteArrayAsync()).Should().Equal(firstBytes);
    }

    [Fact]
    public async Task DeleteHotel_RecreatedWithSameId_OldTokensFailAndEarlierDeletionReplayLeavesNewHotelIntact()
    {
        // Arrange
        await (await ManagerOfA.AddHotelAsync(Hotels.A, "First")).ShouldBeOkAsync();
        var oldVersion = Guid.Parse((await ManagerOfA.HotelsAsync()).Items.Single(h => h.HotelId == Hotels.A).Version);
        var deleteOpId = Guid.CreateVersion7();

        // Act: delete and replay while gone
        var deleted = await PostHotelCommandAsync(ManagerOfA, "/delete", Hotels.A, oldVersion, deleteOpId);
        await deleted.ShouldBeOkAsync();
        var deletedBytes = await deleted.Content.ReadAsByteArrayAsync();
        Encoding.UTF8.GetString(deletedBytes).Should().NotContain("version").And.NotContain("replayed");

        var replayedWhileGone = await PostHotelCommandAsync(ManagerOfA, "/delete", Hotels.A, oldVersion, deleteOpId);
        await replayedWhileGone.ShouldBeOkAsync();
        (await replayedWhileGone.Content.ReadAsByteArrayAsync()).Should().Equal(deletedBytes);

        // New delete or rename while deleted is 404
        (await PostHotelCommandAsync(ManagerOfA, "/delete", Hotels.A, oldVersion, Guid.CreateVersion7())).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await PostHotelCommandAsync(ManagerOfA, "/rename", Hotels.A, oldVersion, Guid.CreateVersion7(), "Ghost")).StatusCode.Should().Be(HttpStatusCode.NotFound);

        // Recreate with the same id: new version never equals the old one
        await (await ManagerOfA.AddHotelAsync(Hotels.A, "Second")).ShouldBeOkAsync();
        var newVersion = Guid.Parse((await ManagerOfA.HotelsAsync()).Items.Single(h => h.HotelId == Hotels.A).Version);
        newVersion.Should().NotBe(oldVersion);

        // Old tokens fail against the recreated hotel
        await (await PostHotelCommandAsync(ManagerOfA, "/rename", Hotels.A, oldVersion, Guid.CreateVersion7(), "Stale"))
            .ShouldBeRefusedAsync("concurrency-conflict");
        await (await PostHotelCommandAsync(ManagerOfA, "/delete", Hotels.A, oldVersion, Guid.CreateVersion7()))
            .ShouldBeRefusedAsync("concurrency-conflict");

        // Replaying the earlier deletion still answers 200 (identical bytes) and leaves the recreated hotel intact
        var replayedAfterRecreate = await PostHotelCommandAsync(ManagerOfA, "/delete", Hotels.A, oldVersion, deleteOpId);
        await replayedAfterRecreate.ShouldBeOkAsync();
        (await replayedAfterRecreate.Content.ReadAsByteArrayAsync()).Should().Equal(deletedBytes);

        // Assert
        var current = (await ManagerOfA.HotelsAsync()).Items.Single(h => h.HotelId == Hotels.A);
        (current.Name, current.Version).Should().Be(("Second", newVersion.ToString()));
    }

    [Fact]
    public async Task AddHotel_ChangedCreateWithSameHotelId_RefusesAndNeverUpdates()
    {
        // Arrange
        var id = Guid.CreateVersion7();
        await (await PostHotelCommandAsync(ManagerOfA, "", Hotels.A, null, id, "Chestnuts")).ShouldBeOkAsync();

        // Act & Assert
        await (await PostHotelCommandAsync(ManagerOfA, "", Hotels.A, null, Guid.CreateVersion7(), "Maples"))
            .ShouldBeRefusedAsync("hotel.already-added");
        await (await PostHotelCommandAsync(ManagerOfA, "", Hotels.A, null, id, "Maples"))
            .ShouldBeRefusedAsync("operation.reused");

        (await ManagerOfA.HotelsAsync()).Items.Single(h => h.HotelId == Hotels.A).Name.Should().Be("Chestnuts");
    }

    [Fact]
    public async Task HotelChanges_NoOpAndStaleVersionWithBrokenRule_JudgesVersionBeforeBusinessRules()
    {
        // Arrange
        await (await ManagerOfA.AddHotelAsync(Hotels.A, "Hotel A")).ShouldBeOkAsync();
        var version = Guid.Parse((await ManagerOfA.HotelsAsync()).Items.Single(h => h.HotelId == Hotels.A).Version);

        // Act & Assert: no-op with current version keeps version
        var noOp = await PostHotelCommandAsync(ManagerOfA, "/rename", Hotels.A, version, Guid.CreateVersion7(), "Hotel A");
        await noOp.ShouldBeOkAsync();
        (await noOp.Content.ReadFromJsonAsync<SavedHotelAnswer>())!.Version.Should().Be(version);
        (await ManagerOfA.HotelsAsync()).Items.Single(h => h.HotelId == Hotels.A).Version.Should().Be(version.ToString());

        // Stale version on no-op, broken name, and delete-with-rooms refuses as concurrency-conflict before business rules
        var stale = Guid.NewGuid();
        await (await PostHotelCommandAsync(ManagerOfA, "/rename", Hotels.A, stale, Guid.CreateVersion7(), "Hotel A"))
            .ShouldBeRefusedAsync("concurrency-conflict");
        await (await PostHotelCommandAsync(ManagerOfA, "/rename", Hotels.A, stale, Guid.CreateVersion7(), ""))
            .ShouldBeRefusedAsync("concurrency-conflict");

        await ManagerOfA.RegisteredAsync(Hotels.A, "101");
        await (await PostHotelCommandAsync(ManagerOfA, "/delete", Hotels.A, stale, Guid.CreateVersion7()))
            .ShouldBeRefusedAsync("concurrency-conflict");
    }

    [Fact]
    public async Task HotelOperations_OtherUserWithSameOperationId_IsIndependent()
    {
        // Arrange
        var id = Guid.CreateVersion7();

        // Act
        await (await PostHotelCommandAsync(ManagerOfA, "", Hotels.A, null, id, "Hotel A")).ShouldBeOkAsync();
        var answerB = await PostHotelCommandAsync(ManagerOfB, "", Hotels.B, null, id, "Hotel B");

        // Assert
        await answerB.ShouldBeOkAsync();
        (await ManagerOfB.HotelsAsync()).Items.Should().ContainSingle(h => h.HotelId == Hotels.B);
    }

    [Fact]
    public async Task HotelOperations_AfterExpiry_RefusesAsExpiredEvenAfterCleanupAndForDeletedHotel()
    {
        // Arrange
        await (await ManagerOfA.AddHotelAsync(Hotels.A, "Hotel A")).ShouldBeOkAsync();
        var version = Guid.Parse((await ManagerOfA.HotelsAsync()).Items.Single(h => h.HotelId == Hotels.A).Version);
        var deleteOpId = Guid.CreateVersion7(_system.Clock.GetUtcNow());

        await (await PostHotelCommandAsync(ManagerOfA, "/delete", Hotels.A, version, deleteOpId)).ShouldBeOkAsync();

        // Act & Assert: within grace period row stays and request is refused as expired
        _system.Clock.Advance(TimeSpan.FromDays(7) + TimeSpan.FromMinutes(30));
        await (await PostHotelCommandAsync(ManagerOfA, "/delete", Hotels.A, version, deleteOpId))
            .ShouldBeRefusedAsync("operation.expired");
        await RunHotelOperationCleanupAsync();
        (await CountHotelOperationRowsAsync(deleteOpId)).Should().Be(1);

        // After grace period row is pruned, and expired deletion ID still refuses as operation.expired (N2)
        _system.Clock.Advance(TimeSpan.FromHours(1));
        await RunHotelOperationCleanupAsync();
        (await CountHotelOperationRowsAsync(deleteOpId)).Should().Be(0);
        await (await PostHotelCommandAsync(ManagerOfA, "/delete", Hotels.A, version, deleteOpId))
            .ShouldBeRefusedAsync("operation.expired");
    }

    [Fact]
    public async Task HotelOperations_AuditRecords_MatchN10ForNotFoundRefusedAndReplay()
    {
        // Arrange
        await (await ManagerOfA.AddHotelAsync(Hotels.A, "Hotel A")).ShouldBeOkAsync();
        var version = Guid.Parse((await ManagerOfA.HotelsAsync()).Items.Single(h => h.HotelId == Hotels.A).Version);
        var renameId = Guid.CreateVersion7(_system.Clock.GetUtcNow());
        var auditBefore = (await _system.RoomManagementAuditAsync()).Count;

        // Act: 1. Succeeded rename + replay
        await (await PostHotelCommandAsync(ManagerOfA, "/rename", Hotels.A, version, renameId, "Hotel Baltic")).ShouldBeOkAsync();
        (await _system.RoomManagementAuditAsync()).Should().HaveCount(auditBefore + 1);
        await (await PostHotelCommandAsync(ManagerOfA, "/rename", Hotels.A, version, renameId, "Hotel Baltic")).ShouldBeOkAsync();
        (await _system.RoomManagementAuditAsync()).Should().HaveCount(auditBefore + 1);

        // 2. Delete then 404 on unknown hotel -> 1 Failed audit record (A24)
        var newVersion = Guid.Parse((await ManagerOfA.HotelsAsync()).Items.Single(h => h.HotelId == Hotels.A).Version);
        await (await PostHotelCommandAsync(ManagerOfA, "/delete", Hotels.A, newVersion, Guid.CreateVersion7())).ShouldBeOkAsync();
        var auditAfterDelete = (await _system.RoomManagementAuditAsync()).Count;

        (await PostHotelCommandAsync(ManagerOfA, "/rename", Hotels.A, newVersion, Guid.CreateVersion7(), "Ghost"))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);

        // Assert
        var afterNotFound = await _system.RoomManagementAuditAsync();
        afterNotFound.Should().HaveCount(auditAfterDelete + 1);
        afterNotFound[^1].Outcome.Should().Be(AuditOutcome.Failed);
    }
}
