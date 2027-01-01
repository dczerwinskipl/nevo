using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using NEvo.Booking.Availability;
using NEvo.Booking.Availability.Persistence;

namespace NEvo.Booking.Tests;

/// <summary>Holds every writer of a room of Availability at its save until all have read the room, so that they overlap.</summary>
internal sealed class AllSaveTogether : SaveChangesInterceptor
{
    private TaskCompletionSource _all = new();
    private int _missing;

    public void Expect(int writers)
    {
        _all = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _missing = writers;
    }

    public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        var all = _all;
        var changesARoom = eventData.Context is AvailabilityDbContext db
            && db.ChangeTracker.Entries().Any(e => e.State == EntityState.Modified);
        if (changesARoom && Volatile.Read(ref _missing) > 0)
        {
            if (Interlocked.Decrement(ref _missing) == 0)
            {
                all.SetResult();
            }

            // Shorter than the time limit of a call to Availability, so that a writer who does not come is seen here.
            await all.Task.WaitAsync(TimeSpan.FromSeconds(4), cancellationToken);
        }

        return result;
    }
}
