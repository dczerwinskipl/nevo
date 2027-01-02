using System.Data.Common;
using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using NEvo.Booking.Hosting;
using NEvo.Booking.Reservations.Persistence;
using static NEvo.Booking.Tests.Scenarios.FailureSteps;

namespace NEvo.Booking.Tests.Scenarios;

/// <summary>Shared T43 (no hidden retry on stale version) and exhausted-retry scenarios for Monolith and Services.</summary>
internal static class ReservationRetryScenarios
{
    public static async Task StaleVersion_IsJudgedOnceWithoutHiddenRetryAsync(IBookingSystem system, ReservationLoadCounter loads)
    {
        // Arrange
        var reception = system.Reservations(Users.ReceptionOfA);
        var roomId = await system.ARoomAsync();
        var reservationId = await reception.ReservedAsync(Hotels.A, roomId, Stay);
        var staleVersion = Guid.NewGuid();
        var operationId = Guid.CreateVersion7();
        loads.Armed = true;

        // Act
        var response = await reception.PostAsJsonAsync("/api/reservations/cancel",
            new { hotelId = Hotels.A, reservationId, version = staleVersion, operationId });

        // Assert
        await response.ShouldBeRefusedAsync("concurrency-conflict");
        loads.Count.Should().Be(1, "T43: an outdated version is final and must never be retried by the host");
    }

    public static async Task ExhaustedConcurrencyRetries_Returns503TryAgainWithoutRecordingAsync(
        IBookingSystem system, AlwaysConcurrencyConflict conflict)
    {
        // Arrange
        var reception = system.Reservations(Users.ReceptionOfA);
        var roomId = await system.ARoomAsync();
        var reservationId = Guid.NewGuid();
        var operationId = Guid.CreateVersion7();
        var body = new { reservationId, hotelId = Hotels.A, roomId, Stay.Start, Stay.End, operationId };
        conflict.Armed = true;

        // Act
        var exhausted = await reception.PostAsJsonAsync("/api/reservations", body);

        // Assert
        exhausted.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        (await exhausted.Content.ReadAsStringAsync()).Should().Contain("operation.try-again");
        conflict.Attempts.Should().Be(4, "1 initial try plus 3 host retries");
        await using var scope = system.ServicesOf(Module.Reservations).CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        (await db.Operations.CountAsync(x => EF.Property<Guid>(x, "OperationId") == operationId)).Should().Be(0);
    }

    public static async Task AfterExhaustedConcurrencyRetries_SameOperationIdSucceedsWhenRetriedAsync(
        IBookingSystem system, AlwaysConcurrencyConflict conflict)
    {
        // Arrange
        var reception = system.Reservations(Users.ReceptionOfA);
        var roomId = await system.ARoomAsync();
        var reservationId = Guid.NewGuid();
        var operationId = Guid.CreateVersion7();
        var body = new { reservationId, hotelId = Hotels.A, roomId, Stay.Start, Stay.End, operationId };
        conflict.Armed = true;
        (await reception.PostAsJsonAsync("/api/reservations", body)).StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        conflict.Armed = false;

        // Act
        var retry = await reception.PostAsJsonAsync("/api/reservations", body);

        // Assert
        await retry.ShouldBeOkAsync();
        await system.ShouldBeAsync(reservationId, "Pending", Stay);
    }
}

internal sealed class ReservationLoadCounter : DbCommandInterceptor
{
    public bool Armed { get; set; }
    public int Count { get; private set; }

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        if (Armed && eventData.Context is ReservationsDbContext && command.CommandText.Contains("SELECT"))
        {
            Count++;
        }

        return ValueTask.FromResult(result);
    }
}

internal sealed class AlwaysConcurrencyConflict : SaveChangesInterceptor
{
    public bool Armed { get; set; }
    public int Attempts { get; private set; }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        if (Armed && eventData.Context is ReservationsDbContext)
        {
            Attempts++;
            throw new DbUpdateConcurrencyException("Simulated persistent store race.");
        }

        return ValueTask.FromResult(result);
    }
}
