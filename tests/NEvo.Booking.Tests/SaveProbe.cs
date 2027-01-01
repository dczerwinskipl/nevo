using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using NEvo.Booking.Availability;
using NEvo.Booking.Availability.Domain;
using NEvo.Booking.Availability.Persistence;
using NEvo.Booking.Reservations.Persistence;

namespace NEvo.Booking.Tests;

/// <summary>Lets a test fail or hold back what a module saves, in whichever host the module runs.</summary>
public sealed class SaveProbe : SaveChangesInterceptor
{
    private Pause? _confirmation;
    private Pause? _eventSave;
    private TaskCompletionSource? _reservationSave;

    /// <summary>Every save of Availability fails while this is set.</summary>
    public bool FailClaims { get; set; }

    /// <summary>Holds back the next confirmation of a claim, until it is released.</summary>
    public Pause PauseNextConfirmation() => _confirmation = new Pause();

    /// <summary>
    /// Holds back the next save that an event leads to in Availability (a claim is removed or a room deactivated), until it is
    /// released.
    /// </summary>
    public Pause PauseNextEventSave() => _eventSave = new Pause();

    /// <summary>Completes when Reservations saves the next time: the operation has read its state by then.</summary>
    public Task NextReservationSave() => (_reservationSave = Signal()).Task;

    public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        if (eventData.Context is AvailabilityDbContext availability)
        {
            if (FailClaims)
            {
                throw new InvalidOperationException("The test fails what Availability saves.");
            }

            var confirms = availability.ChangeTracker.Entries<Claim>().Any(claim => claim.State == EntityState.Modified);
            if (confirms && Interlocked.Exchange(ref _confirmation, null) is { } pause)
            {
                await pause.HoldAsync(cancellationToken);
            }

            var ofAnEvent = availability.ChangeTracker.Entries<Claim>().Any(claim => claim.State == EntityState.Deleted)
                || availability.ChangeTracker.Entries<Room>().Any(room => room.Property(x => x.IsActive).IsModified);
            if (ofAnEvent && Interlocked.Exchange(ref _eventSave, null) is { } eventPause)
            {
                await eventPause.HoldAsync(cancellationToken);
            }
        }
        else if (eventData.Context is ReservationsDbContext reservations &&
                 reservations.ChangeTracker.Entries<Reservations.Domain.Reservation>().Any())
        {
            Interlocked.Exchange(ref _reservationSave, null)?.SetResult();
        }

        return result;
    }

    private static TaskCompletionSource Signal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    public sealed class Pause
    {
        private readonly TaskCompletionSource _reached = Signal();
        private readonly TaskCompletionSource _released = Signal();

        public Task Reached => _reached.Task;

        public void Release() => _released.TrySetResult();

        internal Task HoldAsync(CancellationToken cancellationToken)
        {
            _reached.SetResult();
            return _released.Task.WaitAsync(TimeSpan.FromSeconds(20), cancellationToken);
        }
    }
}
