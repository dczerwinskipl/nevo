using System.Net;
using System.Net.Http.Json;
using System.Text;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NEvo.Booking.Hosting;
using NEvo.Messaging.Operations;
using NEvo.Transactions;

namespace NEvo.Booking.Tests.Scenarios;

public abstract partial class ReservationScenarios
{
    private sealed record SavedAnswer(Guid Version);

    private const string MissingRequiredFieldHotel = "hotelId";
    private const string MissingRequiredFieldOperation = "operationId";
    private const string MissingRequiredFieldVersion = "version";

    private async Task<(Guid RoomId, Guid ReservationId, Guid? Version)> PrepareCommandTargetAsync(string path)
    {
        var roomId = await _system.ARoomAsync();
        if (path.Length == 0)
        {
            return (roomId, Guid.NewGuid(), null);
        }

        var reservationId = await AReservationAsync(roomId, confirmed: false);
        if (path == ReserveAgainPath)
        {
            _system.Clock.Advance(MoreThanTheTimeToConfirm);
        }
        else if (path == "/withdraw-change")
        {
            await (await Reception.ChangePeriodAsync(reservationId, Latest)).ShouldBeOkAsync();
        }

        var version = Guid.Parse((await ReadAsync(reservationId)).Version);
        return (roomId, reservationId, version);
    }

    private Task<HttpResponseMessage> PostReservationCommandAsync(
        HttpClient client, string path, Guid hotelId, Guid reservationId, Guid roomId, Guid? version, Guid operationId, Days? days = null)
    {
        var period = days ?? Later;
        object body = path.Length == 0
            ? new { reservationId, hotelId, roomId, period.Start, period.End, operationId }
            : path == "/change-period"
                ? new { hotelId, reservationId, period.Start, period.End, version, operationId }
                : path == ReserveAgainPath
                    ? new { hotelId, reservationId, newReservationId = NewIdFor(reservationId), version, operationId }
                    : new { hotelId, reservationId, version, operationId };
        return client.PostAsJsonAsync("/api/reservations" + path, body);
    }

    private readonly Dictionary<Guid, Guid> _newIds = [];

    /// <summary>The id of the new reservation when one is reserved again: the same on every try.</summary>
    private Guid NewIdFor(Guid reservationId) =>
        _newIds.TryGetValue(reservationId, out var id) ? id : _newIds[reservationId] = Guid.NewGuid();

    private async Task<int> CountOperationRowsAsync(Guid operationId)
    {
        await using var scope = _system.ServicesOf(Module.Reservations).CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        return await db.Operations.CountAsync(x => EF.Property<Guid>(x, "OperationId") == operationId);
    }

    [Theory]
    [InlineData("", MissingRequiredFieldHotel)]
    [InlineData("", MissingRequiredFieldOperation)]
    [InlineData("/confirm", MissingRequiredFieldHotel)]
    [InlineData("/confirm", MissingRequiredFieldOperation)]
    [InlineData("/confirm", MissingRequiredFieldVersion)]
    [InlineData("/withdraw-change", MissingRequiredFieldHotel)]
    [InlineData("/withdraw-change", MissingRequiredFieldOperation)]
    [InlineData("/withdraw-change", MissingRequiredFieldVersion)]
    [InlineData("/change-period", MissingRequiredFieldHotel)]
    [InlineData("/change-period", MissingRequiredFieldOperation)]
    [InlineData("/change-period", MissingRequiredFieldVersion)]
    [InlineData("/cancel", MissingRequiredFieldHotel)]
    [InlineData("/cancel", MissingRequiredFieldOperation)]
    [InlineData("/cancel", MissingRequiredFieldVersion)]
    [InlineData(ReserveAgainPath, MissingRequiredFieldHotel)]
    [InlineData(ReserveAgainPath, MissingRequiredFieldOperation)]
    [InlineData(ReserveAgainPath, MissingRequiredFieldVersion)]
    [InlineData(ReserveAgainPath, "reservationId")]
    [InlineData(ReserveAgainPath, "newReservationId")]
    public async Task Command_MissingRequiredField_Returns400WithoutCode(string path, string omitted)
    {
        // Arrange
        var (roomId, reservationId, version) = await PrepareCommandTargetAsync(path);
        var fields = new Dictionary<string, object?>
        {
            ["reservationId"] = reservationId,
            ["hotelId"] = Hotels.A,
            ["roomId"] = roomId,
            ["start"] = Later.Start,
            ["end"] = Later.End,
            ["version"] = version ?? Guid.NewGuid(),
            ["operationId"] = Guid.CreateVersion7(),
            ["newReservationId"] = Guid.NewGuid()
        };
        fields.Remove(omitted);

        // Act
        var response = await Reception.PostAsJsonAsync("/api/reservations" + path, fields);
        var body = await response.Content.ReadAsStringAsync();

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        body.Should().NotContain("nevoCode").And.NotContain("operation.malformed");
    }

    [Theory]
    [InlineData("/confirm")]
    [InlineData("/withdraw-change")]
    [InlineData("/change-period")]
    [InlineData("/cancel")]
    [InlineData(ReserveAgainPath)]
    public async Task Command_InvalidVersionFormat_Returns400WithoutCode(string path)
    {
        // Arrange
        var (_, reservationId, _) = await PrepareCommandTargetAsync(path);
        var url = "/api/reservations" + path;
        var operationId = Guid.CreateVersion7();

        // Act
        var nullVersion = await Reception.PostAsJsonAsync(url, new
        {
            hotelId = Hotels.A, reservationId, newReservationId = Guid.NewGuid(), Later.Start, Later.End, version = (string?)null, operationId
        });
        var badVersion = await Reception.PostAsJsonAsync(url, new
        {
            hotelId = Hotels.A, reservationId, newReservationId = Guid.NewGuid(), Later.Start, Later.End, version = "bad", operationId
        });

        // Assert
        nullVersion.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        badVersion.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await badVersion.Content.ReadAsStringAsync()).Should().NotContain("nevoCode");
    }

    [Theory]
    [InlineData("")]
    [InlineData("/confirm")]
    [InlineData("/withdraw-change")]
    [InlineData("/change-period")]
    [InlineData("/cancel")]
    [InlineData(ReserveAgainPath)]
    public async Task Command_MalformedOperationId_Returns400WithMalformedCodeAndRecordsNothing(string path)
    {
        // Arrange
        var (roomId, reservationId, version) = await PrepareCommandTargetAsync(path);
        var notV7 = Guid.NewGuid();

        // Act
        var response = await PostReservationCommandAsync(Reception, path, Hotels.A, reservationId, roomId, version, notV7);
        var body = await response.Content.ReadAsStringAsync();

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        body.Should().Contain("operation.malformed");
        (await CountOperationRowsAsync(notV7)).Should().Be(0);
    }

    [Theory]
    [InlineData("")]
    [InlineData("/confirm")]
    [InlineData("/withdraw-change")]
    [InlineData("/change-period")]
    [InlineData("/cancel")]
    [InlineData(ReserveAgainPath)]
    public async Task Command_UnauthorizedForExistingAndAbsentHotel_ReturnsIdentical403BytesAndRecordsNothing(string path)
    {
        // Arrange
        var (roomId, reservationId, version) = await PrepareCommandTargetAsync(path);
        var absentHotel = Guid.NewGuid();
        var existingId = Guid.CreateVersion7();
        var absentId = Guid.CreateVersion7();

        // Act
        var forExisting = await PostReservationCommandAsync(Reception, path, Hotels.B, reservationId, roomId, version, existingId);
        var forAbsent = await PostReservationCommandAsync(Reception, path, absentHotel, reservationId, roomId, version, absentId);
        var existingBytes = await forExisting.Content.ReadAsByteArrayAsync();
        var absentBytes = await forAbsent.Content.ReadAsByteArrayAsync();

        // Assert
        forExisting.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        forAbsent.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        absentBytes.Should().Equal(existingBytes);
        (await CountOperationRowsAsync(existingId)).Should().Be(0);
        (await CountOperationRowsAsync(absentId)).Should().Be(0);
    }

    [Theory]
    [InlineData("/confirm")]
    [InlineData("/withdraw-change")]
    [InlineData("/change-period")]
    [InlineData("/cancel")]
    [InlineData(ReserveAgainPath)]
    public async Task Command_WrongHotelWithRightForNamedHotel_Returns404AndChangesNothing(string path)
    {
        // Arrange
        var (roomId, reservationId, version) = await PrepareCommandTargetAsync(path);
        var before = await ReadAsync(reservationId);
        var managerOfB = _system.Reservations(Users.ManagerOfB);
        var operationId = Guid.CreateVersion7();

        // Act
        var response = await PostReservationCommandAsync(managerOfB, path, Hotels.B, reservationId, roomId, version, operationId);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await ReadAsync(reservationId)).Should().Be(before);
        (await CountOperationRowsAsync(operationId)).Should().Be(0);
    }

    [Theory]
    [InlineData("/confirm")]
    [InlineData("/withdraw-change")]
    [InlineData("/change-period")]
    [InlineData("/cancel")]
    [InlineData(ReserveAgainPath)]
    public async Task Command_StaleVersionWithBrokenRule_RefusesAsConflictBeforeBusinessRule(string path)
    {
        // Arrange
        var (roomId, reservationId, staleVersion) = await PrepareCommandTargetAsync(path);
        await (await Reception.CancelAsync(reservationId)).ShouldBeOkAsync();
        var operationId = Guid.CreateVersion7();

        // Act
        var response = await PostReservationCommandAsync(Reception, path, Hotels.A, reservationId, roomId, staleVersion, operationId);

        // Assert
        await response.ShouldBeRefusedAsync("concurrency-conflict");
    }

    [Theory]
    [InlineData("/confirm")]
    [InlineData("/withdraw-change")]
    [InlineData("/change-period")]
    [InlineData("/cancel")]
    [InlineData(ReserveAgainPath)]
    public async Task Command_StaleVersionWithoutPermission_Returns403BeforeConflict(string path)
    {
        // Arrange
        var (roomId, reservationId, staleVersion) = await PrepareCommandTargetAsync(path);
        await (await Reception.CancelAsync(reservationId)).ShouldBeOkAsync();
        var denied = _system.Reservations(Users.Nobody);
        var operationId = Guid.CreateVersion7();

        // Act
        var response = await PostReservationCommandAsync(denied, path, Hotels.A, reservationId, roomId, staleVersion, operationId);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await CountOperationRowsAsync(operationId)).Should().Be(0);
    }

    [Theory]
    [InlineData("")]
    [InlineData("/confirm")]
    [InlineData("/withdraw-change")]
    [InlineData("/change-period")]
    [InlineData("/cancel")]
    [InlineData(ReserveAgainPath)]
    public async Task Command_FirstAndReplayAfterLaterEdit_ReturnsIdenticalBytesWithoutReplayedAndWritesNoAudit(string path)
    {
        // Arrange
        var (roomId, reservationId, version) = await PrepareCommandTargetAsync(path);
        var operationId = Guid.CreateVersion7();
        var auditBefore = (await _system.AvailabilityAuditAsync()).Count;

        // Act
        var firstResponse = await PostReservationCommandAsync(Reception, path, Hotels.A, reservationId, roomId, version, operationId);
        await firstResponse.ShouldBeOkAsync();
        var firstBytes = await firstResponse.Content.ReadAsByteArrayAsync();
        var firstText = Encoding.UTF8.GetString(firstBytes);
        var first = (await firstResponse.Content.ReadFromJsonAsync<SavedAnswer>())!;

        // Reserving again answers for the new reservation, and that is the one somebody changes afterwards.
        var answeredFor = path == ReserveAgainPath ? NewIdFor(reservationId) : reservationId;
        if (path != "/cancel")
        {
            await (await Reception.CancelAsync(answeredFor)).ShouldBeOkAsync();
        }

        var presentAfterEdit = await ReadAsync(answeredFor);
        var replayResponse = await PostReservationCommandAsync(Reception, path, Hotels.A, reservationId, roomId, version, operationId);
        await replayResponse.ShouldBeOkAsync();
        var replayBytes = await replayResponse.Content.ReadAsByteArrayAsync();

        // Assert
        firstText.Should().NotContain("replayed");
        first.Version.ToString().Should().NotBe(version?.ToString());
        if (path == "/cancel")
        {
            first.Version.ToString().Should().Be(presentAfterEdit.Version);
        }

        replayBytes.Should().Equal(firstBytes);
        (await ReadAsync(answeredFor)).Should().Be(presentAfterEdit);
        (await CountOperationRowsAsync(operationId)).Should().Be(1);
        (await _system.AvailabilityAuditAsync()).Should().HaveCount(auditBefore);
    }

    [Theory]
    [InlineData("")]
    [InlineData("/confirm")]
    [InlineData("/withdraw-change")]
    [InlineData("/change-period")]
    [InlineData("/cancel")]
    [InlineData(ReserveAgainPath)]
    public async Task Command_SameIdentityWithChangedHotel_RefusesAsReusedAndKeepsOriginal(string path)
    {
        // Arrange
        var (roomId, reservationId, version) = await PrepareCommandTargetAsync(path);
        var managerOfBoth = _system.Reservations(Users.ManagerOfBoth);
        var operationId = Guid.CreateVersion7();
        var first = await PostReservationCommandAsync(managerOfBoth, path, Hotels.A, reservationId, roomId, version, operationId);
        await first.ShouldBeOkAsync();
        var firstBytes = await first.Content.ReadAsByteArrayAsync();

        // Act
        var reused = await PostReservationCommandAsync(managerOfBoth, path, Hotels.B, reservationId, roomId, version, operationId);

        // Assert
        await reused.ShouldBeRefusedAsync("operation.reused");
        var replay = await PostReservationCommandAsync(managerOfBoth, path, Hotels.A, reservationId, roomId, version, operationId);
        await replay.ShouldBeOkAsync();
        (await replay.Content.ReadAsByteArrayAsync()).Should().Equal(firstBytes);
    }

    [Theory]
    [InlineData("")]
    [InlineData("/confirm")]
    [InlineData("/withdraw-change")]
    [InlineData("/change-period")]
    [InlineData("/cancel")]
    [InlineData(ReserveAgainPath)]
    public async Task Command_SameIdentityWithDifferentContents_RefusesAsReusedAndKeepsOriginal(string path)
    {
        // Arrange
        var (roomId, reservationId, version) = await PrepareCommandTargetAsync(path);
        var operationId = Guid.CreateVersion7();
        var first = await PostReservationCommandAsync(Reception, path, Hotels.A, reservationId, roomId, version, operationId);
        await first.ShouldBeOkAsync();
        var firstAnswer = (await first.Content.ReadFromJsonAsync<SavedAnswer>())!;

        // Act
        var reused = await PostReservationCommandAsync(
            Reception, path, Hotels.A, path.Length == 0 ? Guid.NewGuid() : reservationId, roomId, firstAnswer.Version, operationId);

        // Assert
        await reused.ShouldBeRefusedAsync("operation.reused");
    }

    [Fact]
    public async Task Command_SameIdentityForDifferentKindOfOperation_RefusesAsReused()
    {
        // Arrange
        var roomId = await _system.ARoomAsync();
        var reservationId = Guid.NewGuid();
        var operationId = Guid.CreateVersion7();
        var created = await PostReservationCommandAsync(Reception, "", Hotels.A, reservationId, roomId, version: null, operationId, Stay);
        await created.ShouldBeOkAsync();
        var version = (await created.Content.ReadFromJsonAsync<SavedAnswer>())!.Version;

        // Act
        var response = await PostReservationCommandAsync(Reception, "/confirm", Hotels.A, reservationId, roomId, version, operationId);

        // Assert
        await response.ShouldBeRefusedAsync("operation.reused");
        (await ReadAsync(reservationId)).Status.Should().Be("Pending");
    }

    [Theory]
    [InlineData("")]
    [InlineData("/confirm")]
    [InlineData("/withdraw-change")]
    [InlineData("/change-period")]
    [InlineData("/cancel")]
    [InlineData(ReserveAgainPath)]
    public async Task Command_FreshIdentityWithStaleVersionOrExistingId_RefusesWithoutChangingState(string path)
    {
        // Arrange
        var (roomId, reservationId, version) = await PrepareCommandTargetAsync(path);
        await (await PostReservationCommandAsync(Reception, path, Hotels.A, reservationId, roomId, version, Guid.CreateVersion7()))
            .ShouldBeOkAsync();
        var expectedCode = path.Length == 0 ? "reservation.already-made" : "concurrency-conflict";
        var freshId = Guid.CreateVersion7();

        // Act
        var first = await PostReservationCommandAsync(Reception, path, Hotels.A, reservationId, roomId, version, freshId);
        var replay = await PostReservationCommandAsync(Reception, path, Hotels.A, reservationId, roomId, version, freshId);

        // Assert
        await first.ShouldBeRefusedAsync(expectedCode);
        await replay.ShouldBeRefusedAsync(expectedCode);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task Hold_SameUuidForTwoUsers_KeepsIndependentPeriods(bool proposal, bool reverse)
    {
        // Arrange
        var roomId = await _system.ARoomAsync();
        var operationId = Guid.CreateVersion7();
        var other = _system.Reservations(Users.ManagerOfA);
        var path = proposal ? "/change-period" : "";

        async Task<Guid> HoldAsync(HttpClient client, Days original, Days days)
        {
            var reservationId = proposal ? await AReservationAsync(roomId, confirmed: true, original) : Guid.NewGuid();
            Guid? version = proposal ? Guid.Parse((await ReadAsync(reservationId)).Version) : null;
            var firstResponse = await PostReservationCommandAsync(client, path, Hotels.A, reservationId, roomId, version, operationId, days);
            await firstResponse.ShouldBeOkAsync();
            var firstBytes = await firstResponse.Content.ReadAsByteArrayAsync();
            var replayResponse = await PostReservationCommandAsync(client, path, Hotels.A, reservationId, roomId, version, operationId, days);
            await replayResponse.ShouldBeOkAsync();
            (await replayResponse.Content.ReadAsByteArrayAsync()).Should().Equal(firstBytes);
            return reservationId;
        }

        // Act
        var first = await HoldAsync(reverse ? other : Reception, Stay, Later);
        var second = await HoldAsync(reverse ? Reception : other, new Days(16, 18), Latest);

        // Assert
        await ShouldBeTakenAsync(roomId, Later, Latest);
        await (await other.ConfirmAsync(first)).ShouldBeOkAsync();
        await (proposal ? await Reception.WithdrawChangeAsync(second) : await Reception.CancelAsync(second)).ShouldBeOkAsync();
        await ShouldBecomeFreeAsync(roomId, Latest);
        await ShouldBeTakenAsync(roomId, Later);
    }

    [Fact]
    public async Task Operations_AfterExpiryWithinGracePeriod_RefusesAsExpiredAndKeepsRow()
    {
        // Arrange
        var roomId = await _system.ARoomAsync();
        var operationId = Guid.CreateVersion7(_system.Clock.GetUtcNow());
        var reservationId = Guid.NewGuid();
        await (await PostReservationCommandAsync(Reception, "", Hotels.A, reservationId, roomId, version: null, operationId, Stay))
            .ShouldBeOkAsync();
        _system.Clock.Advance(TimeSpan.FromDays(7) + TimeSpan.FromMinutes(30));

        // Act
        var expired = await PostReservationCommandAsync(Reception, "", Hotels.A, reservationId, roomId, version: null, operationId, Stay);
        await RunOperationCleanupAsync();

        // Assert
        await expired.ShouldBeRefusedAsync("operation.expired");
        (await CountOperationRowsAsync(operationId)).Should().Be(1);
    }

    [Fact]
    public async Task Operations_AfterExpiryAndCleanup_RemovesRowAndStillRefusesAsExpired()
    {
        // Arrange
        var roomId = await _system.ARoomAsync();
        var operationId = Guid.CreateVersion7(_system.Clock.GetUtcNow());
        var unknown = Guid.CreateVersion7(_system.Clock.GetUtcNow());
        var reservationId = Guid.NewGuid();
        await (await PostReservationCommandAsync(Reception, "", Hotels.A, reservationId, roomId, version: null, operationId, Stay))
            .ShouldBeOkAsync();
        _system.Clock.Advance(TimeSpan.FromDays(7) + TimeSpan.FromMinutes(30));
        var recentRefusalId = Guid.CreateVersion7(_system.Clock.GetUtcNow());
        await (await PostReservationCommandAsync(Reception, "", Hotels.A, reservationId, roomId, version: null, recentRefusalId, Stay))
            .ShouldBeRefusedAsync("reservation.already-made");
        _system.Clock.Advance(TimeSpan.FromHours(1));

        // Act
        await RunOperationCleanupAsync();
        var expiredKnown = await PostReservationCommandAsync(Reception, "", Hotels.A, reservationId, roomId, version: null, operationId, Stay);
        var expiredUnknown = await PostReservationCommandAsync(Reception, "", Hotels.A, reservationId, roomId, version: null, unknown, Stay);

        // Assert
        (await CountOperationRowsAsync(operationId)).Should().Be(0);
        (await CountOperationRowsAsync(recentRefusalId)).Should().Be(1);
        await expiredKnown.ShouldBeRefusedAsync("operation.expired");
        await expiredUnknown.ShouldBeRefusedAsync("operation.expired");
    }

    [Theory]
    [InlineData("/confirm")]
    [InlineData("/withdraw-change")]
    public async Task NoOp_CurrentVersion_SucceedsAndKeepsVersionUnchanged(string path)
    {
        // Arrange
        var reservationId = await AReservationAsync(await _system.ARoomAsync(), confirmed: true);
        var version = Guid.Parse((await ReadAsync(reservationId)).Version);

        // Act
        var response = await PostReservationCommandAsync(Reception, path, Hotels.A, reservationId, Guid.Empty, version, Guid.CreateVersion7());

        // Assert
        await response.ShouldBeOkAsync();
        (await response.Content.ReadFromJsonAsync<SavedAnswer>())!.Version.Should().Be(version);
        (await ReadAsync(reservationId)).Version.Should().Be(version.ToString());
    }

    [Theory]
    [InlineData("/confirm")]
    [InlineData("/withdraw-change")]
    public async Task NoOp_StaleVersion_RefusesAsConflictAndKeepsVersion(string path)
    {
        // Arrange
        var reservationId = await AReservationAsync(await _system.ARoomAsync(), confirmed: true);
        var version = Guid.Parse((await ReadAsync(reservationId)).Version);

        // Act
        var response = await PostReservationCommandAsync(Reception, path, Hotels.A, reservationId, Guid.Empty, Guid.NewGuid(), Guid.CreateVersion7());

        // Assert
        await response.ShouldBeRefusedAsync("concurrency-conflict");
        (await ReadAsync(reservationId)).Version.Should().Be(version.ToString());
    }

    [Fact]
    public async Task Reserve_AfterTheRoomIsFree_ReplaysTheRefusal()
    {
        // Arrange
        var roomId = await _system.ARoomAsync();
        var held = await AReservationAsync(roomId, confirmed: false);
        var reservationId = Guid.NewGuid();
        var operationId = Guid.CreateVersion7();

        // Act
        await (await PostReservationCommandAsync(Reception, "", Hotels.A, reservationId, roomId, null, operationId, Stay))
            .ShouldBeRefusedAsync("room.not-available");
        await (await Reception.CancelAsync(held)).ShouldBeOkAsync();
        await ShouldBecomeFreeAsync(roomId, Stay);

        // Assert
        await (await PostReservationCommandAsync(Reception, "", Hotels.A, reservationId, roomId, null, operationId, Stay))
            .ShouldBeRefusedAsync("room.not-available");
        await (await PostReservationCommandAsync(Reception, "", Hotels.A, reservationId, roomId, null, operationId, Later))
            .ShouldBeRefusedAsync("operation.reused");
        await (await PostReservationCommandAsync(Reception, "", Hotels.A, reservationId, roomId, null, Guid.CreateVersion7(), Stay))
            .ShouldBeOkAsync();
    }

    [Fact]
    public async Task Operations_FutureIdentity_AllowsWithinOneDayAndRefusesBeyondOneDayWithoutRecording()
    {
        // Arrange
        var roomId = await _system.ARoomAsync();
        var now = _system.Clock.GetUtcNow();
        var inside = Guid.CreateVersion7(now.AddHours(23));
        var outside = Guid.CreateVersion7(now.AddDays(1).AddMinutes(1));

        // Act
        var tooFar = await PostReservationCommandAsync(Reception, "", Hotels.A, Guid.NewGuid(), roomId, null, outside, Stay);
        var accepted = await PostReservationCommandAsync(Reception, "", Hotels.A, Guid.NewGuid(), roomId, null, inside, Stay);

        // Assert
        tooFar.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await tooFar.Content.ReadAsStringAsync()).Should().Contain("operation.malformed");
        (await CountOperationRowsAsync(outside)).Should().Be(0);

        await accepted.ShouldBeOkAsync();
        (await CountOperationRowsAsync(inside)).Should().Be(1);
    }

    [Fact]
    public async Task Operations_UnreadableBody_Returns4xxWithoutCode()
    {
        // Act
        var noBody = await Reception.PostAsync("/api/reservations", null);
        using var badJson = new StringContent("{", Encoding.UTF8, "application/json");
        var malformedJson = await Reception.PostAsync("/api/reservations/confirm", badJson);

        // Assert
        ((int)noBody.StatusCode).Should().BeInRange(400, 499);
        (await noBody.Content.ReadAsStringAsync()).Should().NotContain("nevoCode").And.NotContain("operation.malformed");
        malformedJson.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await malformedJson.Content.ReadAsStringAsync()).Should().NotContain("nevoCode").And.NotContain("operation.malformed");
    }

    private async Task RunOperationCleanupAsync()
    {
        await using var scope = _system.ServicesOf(Module.Reservations).CreateAsyncScope();
        var executor = scope.ServiceProvider.GetRequiredService<ITransactionalExecutor>();
        var cutoff = _system.Clock.GetUtcNow() - TimeSpan.FromHours(1);
        var removed = await executor.ExecuteAsync<IOperationStore, int>(
            new TransactionPolicy(TransactionPropagation.RequiresNew, StoreKey: BookingDatabase.StoreKey, RetryMode: TransactionRetryMode.Disabled),
            (store, ct) => store.RemoveAsync(cutoff, 500, ct),
            CancellationToken.None);
        removed.IfLeft(error => throw error);
    }
}
