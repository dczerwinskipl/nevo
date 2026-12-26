using static LanguageExt.Prelude;

namespace NEvo.Booking.Availability.Domain;

/// <summary>
/// A room as Availability knows it, with everything that claims it. Two valid claims never overlap,
/// whether they are reservations or maintenance.
/// </summary>
public sealed class Room
{
    private readonly List<Claim> _claims = [];
    private readonly List<Maintenance> _maintenances = [];

    private Room(Guid id, Guid hotelId)
    {
        Id = id;
        HotelId = hotelId;
    }

    public Guid Id { get; private set; }

    public Guid HotelId { get; private set; }

    public bool IsActive { get; private set; } = true;

    /// <summary>Raised by every change, so that of two simultaneous writers one can be made to fail.</summary>
    public int Version { get; private set; }

    public IReadOnlyList<Claim> Claims => _claims;

    public IReadOnlyList<Maintenance> Maintenances => _maintenances;

    public static Room Register(Guid id, Guid hotelId) => new(id, hotelId);

    /// <summary>A deactivated room takes no new claims and keeps the existing ones.</summary>
    public void Deactivate()
    {
        if (!IsActive)
        {
            return;
        }

        IsActive = false;
        Version++;
    }

    public bool IsFree(Period period, DateTimeOffset now) => IsActive && !IsClaimed(period, now);

    /// <summary>Repeating a hold that is still valid succeeds and changes nothing.</summary>
    public Either<Refusal, Unit> Hold(Guid holdId, Guid reservationId, Guid hotelId, Period period, TimeSpan duration, DateTimeOffset now)
    {
        if (hotelId != HotelId)
        {
            return Refusals.RoomUnknown;
        }

        if (FindClaim(holdId) is { } existing && existing.IsValid(now))
        {
            return unit;
        }

        if (!IsFree(period, now))
        {
            return Refusals.RoomNotAvailable;
        }

        _claims.RemoveAll(claim => claim.HoldId == holdId);
        _claims.Add(new Claim(holdId, reservationId, period, now + duration));
        Version++;
        return unit;
    }

    /// <summary>Makes a hold firm. Confirming a firm claim succeeds again.</summary>
    public Either<Refusal, Unit> ConfirmClaim(Guid holdId, DateTimeOffset now)
    {
        var claim = FindClaim(holdId);
        if (claim is null || !claim.IsValid(now))
        {
            return Refusals.HoldExpired;
        }

        if (!claim.IsFirm)
        {
            claim.Confirm();
            Version++;
        }

        return unit;
    }

    /// <summary>Removes a hold that is not firm. A firm or unknown one is left as it is.</summary>
    public void ReleaseHold(Guid holdId) => Remove(claim => claim.HoldId == holdId && !claim.IsFirm);

    /// <summary>Removes one claim of a reservation, also a firm one, after the reservation gave up its period.</summary>
    public void GiveUp(Guid reservationId, Guid holdId) =>
        Remove(claim => claim.ReservationId == reservationId && claim.HoldId == holdId);

    /// <summary>Removes every claim of a cancelled reservation.</summary>
    public void CancelReservation(Guid reservationId) => Remove(claim => claim.ReservationId == reservationId);

    public Either<Refusal, Unit> PlanMaintenance(Guid maintenanceId, Period period, DateTimeOffset now)
    {
        if (maintenanceId == Guid.Empty)
        {
            return Refusals.MissingMaintenanceId;
        }

        if (_maintenances.Any(maintenance => maintenance.Id == maintenanceId))
        {
            return Refusals.MaintenanceAlreadyPlanned;
        }

        if (!IsFree(period, now))
        {
            return Refusals.RoomNotAvailable;
        }

        _maintenances.Add(new Maintenance(maintenanceId, period));
        Version++;
        return unit;
    }

    /// <summary>Also allowed for a deactivated room: the maintenance is not a new claim.</summary>
    public Either<Refusal, Unit> ChangeMaintenance(Guid maintenanceId, Period period, DateTimeOffset now) =>
        FindPlanned(maintenanceId).Bind<Unit>(maintenance =>
        {
            if (IsClaimed(period, now, except: maintenance))
            {
                return Refusals.RoomNotAvailable;
            }

            maintenance.ChangePeriod(period);
            Version++;
            return unit;
        });

    /// <summary>Possible at any time, also before the planned end. The room is free again at once.</summary>
    public Either<Refusal, Unit> CompleteMaintenance(Guid maintenanceId) =>
        FindPlanned(maintenanceId).Map(maintenance =>
        {
            maintenance.Complete();
            Version++;
            return unit;
        });

    public Either<Refusal, Unit> CancelMaintenance(Guid maintenanceId) =>
        FindPlanned(maintenanceId).Map(maintenance =>
        {
            maintenance.Cancel();
            Version++;
            return unit;
        });

    private bool IsClaimed(Period period, DateTimeOffset now, Maintenance? except = null) =>
        _claims.Any(claim => claim.IsValid(now) && claim.Period.Overlaps(period))
        || _maintenances.Any(maintenance => maintenance != except
                                            && maintenance.Status == MaintenanceStatus.Planned
                                            && maintenance.Period.Overlaps(period));

    private Claim? FindClaim(Guid holdId) => _claims.Find(claim => claim.HoldId == holdId);

    private Either<Refusal, Maintenance> FindPlanned(Guid maintenanceId)
    {
        var maintenance = _maintenances.Find(candidate => candidate.Id == maintenanceId);
        if (maintenance is null)
        {
            return Refusals.MaintenanceUnknown;
        }

        return maintenance.Status == MaintenanceStatus.Planned ? maintenance : Refusals.MaintenanceNotPlanned;
    }

    private void Remove(Predicate<Claim> match)
    {
        if (_claims.RemoveAll(match) > 0)
        {
            Version++;
        }
    }
}
