using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NEvo.Booking.Operations;
using NEvo.Booking.Reservations;

namespace NEvo.Booking.Tests.Scenarios;

public abstract partial class ReservationScenarios
{
    private sealed record Answer(bool Replayed, string Version);

    [Theory]
    [InlineData("")]
    [InlineData("/confirm")]
    [InlineData("/withdraw-change")]
    [InlineData("/change-period")]
    [InlineData("/cancel")]
    public async Task Write_AfterAnEdit_ReplaysOnlyTheOriginalOperation(string path)
    {
        var roomId = await _system.ARoomAsync();
        var creating = path.Length == 0;
        var reservationId = creating ? Guid.NewGuid() : await AReservationAsync(roomId, false);
        if (path == "/withdraw-change")
            await (await Reception.ChangePeriodAsync(reservationId, Latest)).ShouldBeOkAsync();
        var version = creating ? null : (await ReadAsync(reservationId)).Version;
        var id = Guid.CreateVersion7();
        var url = "/api/reservations" + path;
        Task<HttpResponseMessage> Send(HttpClient client, Guid operationId, string? seen, Guid target) =>
            client.PostAsJsonAsync(url, new { reservationId = target, operationId, version = seen,
                hotelId = Hotels.A, roomId, Later.Start, Later.End });

        (await Send(Reception, Guid.NewGuid(), version, reservationId)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var missing = await Reception.PostAsJsonAsync(url, new { reservationId, version, hotelId = Hotels.A, roomId });
        missing.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await missing.Content.ReadAsStringAsync()).Should().Contain("operation.malformed");
        if (!creating)
        {
            (await Send(Reception, id, null, reservationId)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await Send(Reception, id, "bad", reservationId)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        }
        var denied = _system.Reservations(Users.Nobody);
        (await Send(denied, id, version, reservationId)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        await using var scope = _system.ServicesOf(Module.Reservations).CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ReservationsDbContext>();
        var records = db.Set<UserOperation>().Where(x => x.OperationId == id);
        (await records.AnyAsync()).Should().BeFalse();

        // Reservations has no audit of its own. Holding or releasing a room must not add maintenance entries.
        var before = (await _system.AvailabilityAuditAsync()).Count;
        var response = await Send(Reception, id, version, reservationId);
        (await _system.AvailabilityAuditAsync()).Should().HaveCount(before);
        await response.ShouldBeOkAsync();
        var first = (await response.Content.ReadFromJsonAsync<Answer>())!;
        first.Replayed.Should().BeFalse();
        first.Version.Should().Be((await ReadAsync(reservationId)).Version).And.NotBe(version);
        if (path != "/cancel")
            await (await Reception.CancelAsync(reservationId)).ShouldBeOkAsync();
        var present = await ReadAsync(reservationId);
        var audit = (await _system.AvailabilityAuditAsync()).Count;
        var replay = await Send(Reception, id, version, reservationId);
        (await replay.Content.ReadFromJsonAsync<Answer>()).Should().Be(first with { Replayed = true });
        (await _system.AvailabilityAuditAsync()).Should().HaveCount(audit);
        (await ReadAsync(reservationId)).Should().Be(present);
        (await records.CountAsync()).Should().Be(1);
        (await Send(denied, id, version, reservationId)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        await (await Send(Reception, id, first.Version, creating ? Guid.NewGuid() : reservationId))
            .ShouldBeRefusedAsync("operation.reused");
        var fresh = Guid.CreateVersion7();
        for (var i = 0; i < 2; i++)
            await (await Send(Reception, fresh, version, reservationId))
                .ShouldBeRefusedAsync(creating ? "reservation.already-made" : "concurrency-conflict");
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task Hold_SameUuidForTwoUsers_KeepsIndependentPeriods(bool proposal, bool reverse)
    {
        var roomId = await _system.ARoomAsync();
        var operationId = Guid.CreateVersion7();
        var other = _system.Reservations(Users.ManagerOfA);
        async Task<Guid> Hold(HttpClient client, Days original, Days days)
        {
            var reservationId = proposal ? await AReservationAsync(roomId, true, original) : Guid.NewGuid();
            var version = proposal ? (await ReadAsync(reservationId)).Version : null;
            var url = proposal ? "/api/reservations/change-period" : "/api/reservations";
            var request = new { operationId, reservationId, version, hotelId = Hotels.A, roomId, days.Start, days.End };
            await (await client.PostAsJsonAsync(url, request)).ShouldBeOkAsync();
            (await (await client.PostAsJsonAsync(url, request)).Content.ReadFromJsonAsync<Answer>())!.Replayed.Should().BeTrue();
            return reservationId;
        }

        var first = await Hold(reverse ? other : Reception, Stay, Later);
        var second = await Hold(reverse ? Reception : other, new Days(16, 18), Latest);
        await ShouldBeTakenAsync(roomId, Later, Latest);
        await (await other.ConfirmAsync(first)).ShouldBeOkAsync();
        await (proposal ? await Reception.WithdrawChangeAsync(second) : await Reception.CancelAsync(second)).ShouldBeOkAsync();
        await ShouldBecomeFreeAsync(roomId, Latest);
        await ShouldBeTakenAsync(roomId, Later);
    }

    [Fact]
    public async Task Operations_AfterExpiry_AreNeverAppliedEvenAfterCleanup()
    {
        var roomId = await _system.ARoomAsync();
        var operationId = Guid.CreateVersion7();
        var reservationId = Guid.NewGuid();
        Task<HttpResponseMessage> Send(Guid id) => Reception.PostAsJsonAsync("/api/reservations",
            new { roomId, reservationId, hotelId = Hotels.A, operationId = id, Stay.Start, Stay.End });
        await (await Send(operationId)).ShouldBeOkAsync();
        var unknown = Guid.CreateVersion7();
        await using var scope = _system.ServicesOf(Module.Reservations).CreateAsyncScope();
        var services = scope.ServiceProvider;
        var rows = services.GetRequiredService<ReservationsDbContext>().Set<UserOperation>();
        var cleanup = services.GetServices<IHostedService>().OfType<OperationCleanup<ReservationsDbContext>>().Single();
        _system.Clock.Advance(TimeSpan.FromDays(7) + TimeSpan.FromMinutes(30));
        await (await Send(operationId)).ShouldBeRefusedAsync("operation.expired");
        await cleanup.CleanAsync(default);
        (await rows.AnyAsync()).Should().BeTrue();
        await (await Send(Guid.CreateVersion7(_system.Clock.GetUtcNow()))).ShouldBeRefusedAsync("reservation.already-made");
        _system.Clock.Advance(TimeSpan.FromHours(1));
        await cleanup.CleanAsync(default);
        (await rows.SingleAsync()).State.Should().Be(Outcome.Refused);
        await (await Send(operationId)).ShouldBeRefusedAsync("operation.expired");
        await (await Send(unknown)).ShouldBeRefusedAsync("operation.expired");
    }

    [Fact]
    public async Task NoOp_CurrentAndStale_OnlyAcceptsTheSeenVersion()
    {
        var reservationId = await AReservationAsync(await _system.ARoomAsync(), true);
        var version = (await ReadAsync(reservationId)).Version;
        foreach (var path in new[] { "/confirm", "/withdraw-change" })
        {
            Task<HttpResponseMessage> Send(string seen) => Reception.PostAsJsonAsync("/api/reservations" + path,
                new { reservationId, version = seen, operationId = Guid.CreateVersion7() });
            await (await Send(version)).ShouldBeOkAsync();
            await (await Send(Guid.NewGuid().ToString("N"))).ShouldBeRefusedAsync("concurrency-conflict");
            (await ReadAsync(reservationId)).Version.Should().Be(version);
        }
    }

    [Fact]
    public async Task Reserve_AfterTheRoomIsFree_ReplaysTheRefusal()
    {
        var roomId = await _system.ARoomAsync();
        var held = await AReservationAsync(roomId, false);
        var reservationId = Guid.NewGuid();
        var id = Guid.CreateVersion7();
        Task<HttpResponseMessage> Send(Guid operationId, Days days) => Reception.PostAsJsonAsync("/api/reservations",
            new { roomId, reservationId, hotelId = Hotels.A, operationId, days.Start, days.End });

        await (await Send(id, Stay)).ShouldBeRefusedAsync("room.not-available");
        await (await Reception.CancelAsync(held)).ShouldBeOkAsync();
        await ShouldBecomeFreeAsync(roomId, Stay);
        await (await Send(id, Stay)).ShouldBeRefusedAsync("room.not-available");
        await (await Send(id, Later)).ShouldBeRefusedAsync("operation.reused");
        await (await Send(Guid.CreateVersion7(), Stay)).ShouldBeOkAsync();
    }

    [Fact]
    public async Task Operations_FutureIdentity_AllowsWithinOneDayAndRefusesBeyondOneDayWithoutRecording()
    {
        var roomId = await _system.ARoomAsync();
        var now = _system.Clock.GetUtcNow();
        var inside = Guid.CreateVersion7(now.AddHours(23));
        var outside = Guid.CreateVersion7(now.AddDays(1).AddMinutes(1));

        Task<HttpResponseMessage> Send(Guid operationId) => Reception.PostAsJsonAsync("/api/reservations",
            new { roomId, reservationId = Guid.NewGuid(), hotelId = Hotels.A, operationId, Stay.Start, Stay.End });

        var tooFar = await Send(outside);
        tooFar.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await tooFar.Content.ReadAsStringAsync()).Should().Contain("operation.malformed");

        await using var scope = _system.ServicesOf(Module.Reservations).CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ReservationsDbContext>();
        (await db.Set<UserOperation>().AnyAsync(x => x.OperationId == outside)).Should().BeFalse();

        await (await Send(inside)).ShouldBeOkAsync();
        (await db.Set<UserOperation>().AnyAsync(x => x.OperationId == inside)).Should().BeTrue();
    }

    [Fact]
    public async Task Operations_UnreadableBody_Returns4xxWithoutCode()
    {
        var noBody = await Reception.PostAsync("/api/reservations", null);
        ((int)noBody.StatusCode).Should().BeInRange(400, 499);
        (await noBody.Content.ReadAsStringAsync()).Should().NotContain("nevoCode").And.NotContain("operation.malformed");

        using var badJson = new StringContent("{", System.Text.Encoding.UTF8, "application/json");
        var malformedJson = await Reception.PostAsync("/api/reservations/confirm", badJson);
        malformedJson.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await malformedJson.Content.ReadAsStringAsync()).Should().NotContain("nevoCode").And.NotContain("operation.malformed");
    }

    [Fact]
    public async Task Operations_SameIdentityForDifferentKindOfOperation_RefusesAsReused()
    {
        var roomId = await _system.ARoomAsync();
        var reservationId = Guid.NewGuid();
        var id = Guid.CreateVersion7();

        var created = await Reception.PostAsJsonAsync("/api/reservations",
            new { roomId, reservationId, hotelId = Hotels.A, operationId = id, Stay.Start, Stay.End });
        await created.ShouldBeOkAsync();
        var version = (await created.Content.ReadFromJsonAsync<Answer>())!.Version;

        await (await Reception.PostAsJsonAsync("/api/reservations/confirm",
            new { reservationId, operationId = id, version })).ShouldBeRefusedAsync("operation.reused");
        (await ReadAsync(reservationId)).Status.Should().Be("Pending");
    }
}
