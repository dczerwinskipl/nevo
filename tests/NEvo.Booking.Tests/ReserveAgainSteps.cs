using System.Data.Common;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using NEvo.Booking.Hosting;
using NEvo.Booking.Tests.Scenarios;
using static NEvo.Booking.Tests.Scenarios.FailureSteps;

namespace NEvo.Booking.Tests;

/// <summary>One "Reserve again" as it is sent, so that a test can send exactly the same once more.</summary>
internal sealed record ReserveAgainRequest(Guid HotelId, Guid ReservationId, Guid NewReservationId, Guid Version, Guid OperationId);

/// <summary>Steps of "Reserve again" that the tests of failures in both setups share.</summary>
internal static class ReserveAgainSteps
{
    /// <summary>Waiting reservations of one room, whose time to confirm is over, each with a request to reserve it again.</summary>
    public static async Task<ReserveAgainRequest[]> RanOutAsync(this IBookingSystem system, Guid roomId, params Days[] periods)
    {
        var reception = system.Reservations(Users.ReceptionOfA);
        var ids = new List<Guid>();
        foreach (var days in periods)
        {
            ids.Add(await reception.ReservedAsync(Hotels.A, roomId, days));
        }

        system.Clock.Advance(MoreThanTheTimeToConfirm);
        var requests = new List<ReserveAgainRequest>();
        foreach (var id in ids)
        {
            var version = Guid.Parse((await reception.ReservationAsync(id)).Version);
            requests.Add(new(Hotels.A, id, Guid.NewGuid(), version, Guid.CreateVersion7()));
        }

        return [.. requests];
    }

    public static Task<HttpResponseMessage> ReserveAgainAsync(this HttpClient client, ReserveAgainRequest request) =>
        client.PostAsJsonAsync("/api/reservations/reserve-again", request);
}

/// <summary>
/// Holds the first two saves that match until both are there, so that two requests have read the same state before either of
/// them writes. Both hosts get the same one.
/// </summary>
internal sealed class BothAtSave(Func<DbContext, bool> save) : SaveChangesInterceptor
{
    private readonly TaskCompletionSource _both = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _arrived;

    public bool Armed { get; set; }

    /// <summary>True when two saves were held at the same moment.</summary>
    public bool Met => _both.Task.IsCompletedSuccessfully;

    public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        if (Armed && save(eventData.Context!))
        {
            var arrived = Interlocked.Increment(ref _arrived);
            if (arrived == 2)
            {
                _both.SetResult();
            }

            if (arrived <= 2)
            {
                await _both.Task.WaitAsync(TimeSpan.FromSeconds(20), cancellationToken);
            }
        }

        return result;
    }
}

/// <summary>Fails the host when it writes the result of an operation: after the handler, before the commit.</summary>
internal sealed class FailBeforeCommit : DbCommandInterceptor
{
    public bool Armed { get; set; }

    public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        Fail(command, eventData);
        return ValueTask.FromResult(result);
    }

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        Fail(command, eventData);
        return ValueTask.FromResult(result);
    }

    private void Fail(DbCommand command, CommandEventData eventData)
    {
        if (Armed && eventData.Context is OperationsDbContext && command.CommandText.Contains("UPDATE", StringComparison.Ordinal))
        {
            throw new InvalidOperationException("The test fails the host before it commits.");
        }
    }
}
