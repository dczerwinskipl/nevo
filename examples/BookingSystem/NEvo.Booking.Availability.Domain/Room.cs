using static LanguageExt.Prelude;

namespace NEvo.Booking.Availability.Domain;

/// <summary>
/// A room as Availability knows it, with everything that claims it. Valid claims and maintenance never overlap,
/// except open holds of the same reservation for identical days.
/// </summary>
public sealed class Room : AggregateRoot<RoomId>
{
    private readonly List<Claim> _claims = [];
    private readonly List<Maintenance> _maintenances = [];

    private Room(RoomId id, HotelId hotelId)
        : base(id)
    {
        HotelId = hotelId;
    }

    // For persistence.
    private Room()
    {
    }

    public HotelId HotelId { get; private set; }

    public bool IsActive { get; private set; } = true;

    /// <summary>Raised by every change, so that of two simultaneous writers one can be made to fail.</summary>
    public int Version { get; private set; }

    public IReadOnlyList<Claim> Claims => _claims;

    public IReadOnlyList<Maintenance> Maintenances => _maintenances;

    public static Room Register(RoomId id, HotelId hotelId) => new(id, hotelId);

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
    public Either<Refusal, Unit> Hold(HoldId holdId, ReservationId reservationId, HotelId hotelId, Period period, TimeSpan duration, DateTimeOffset now)
    {
        if (hotelId != HotelId)
        {
            return Refusals.RoomUnknown;
        }

        if (FindClaim(holdId) is { } existing && existing.IsValid(now))
        {
            return unit;
        }

        if (!IsActive || IsBlockedForHold(reservationId, period, now))
        {
            return Refusals.RoomNotAvailable;
        }

        _claims.RemoveAll(claim => claim.HoldId == holdId);
        _claims.Add(new Claim(holdId, reservationId, period, now + duration));
        Version++;
        return unit;
    }

    /// <summary>Makes a hold firm. Confirming a firm claim succeeds again.</summary>
    public Either<Refusal, Unit> ConfirmClaim(HoldId holdId, DateTimeOffset now)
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
    public void ReleaseHold(HoldId holdId) => Remove(claim => claim.HoldId == holdId && !claim.IsFirm);

    /// <summary>Removes one claim of a reservation, also a firm one, after the reservation gave up its period.</summary>
    public void GiveUp(ReservationId reservationId, HoldId holdId) =>
        Remove(claim => claim.ReservationId == reservationId && claim.HoldId == holdId);

    /// <summary>Removes every claim of a cancelled reservation.</summary>
    public void CancelReservation(ReservationId reservationId) => Remove(claim => claim.ReservationId == reservationId);

    public Either<Refusal, Unit> PlanMaintenance(MaintenanceId maintenanceId, Period period, DateTimeOffset now)
    {
        if (maintenanceId.Value == Guid.Empty)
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
        Raise(new MaintenancePlanned(Id, maintenanceId));
        Version++;
        return unit;
    }

    /// <summary>Also allowed for a deactivated room: the maintenance is not a new claim.</summary>
    public Either<Refusal, Unit> ChangeMaintenance(MaintenanceId maintenanceId, Period period, DateTimeOffset now) =>
        FindPlanned(maintenanceId).Bind<Unit>(maintenance =>
        {
            if (IsClaimed(period, now, except: maintenance))
            {
                return Refusals.RoomNotAvailable;
            }

            maintenance.ChangePeriod(period);
            Raise(new MaintenanceChanged(Id, maintenanceId));
            Version++;
            return unit;
        });

    /// <summary>Possible at any time, also before the planned end. The room is free again at once.</summary>
    public Either<Refusal, Unit> CompleteMaintenance(MaintenanceId maintenanceId) =>
        FindPlanned(maintenanceId).Map(maintenance =>
        {
            maintenance.Complete();
            Raise(new MaintenanceCompleted(Id, maintenanceId));
            Version++;
            return unit;
        });

    public Either<Refusal, Unit> CancelMaintenance(MaintenanceId maintenanceId) =>
        FindPlanned(maintenanceId).Map(maintenance =>
        {
            maintenance.Cancel();
            Raise(new MaintenanceCancelled(Id, maintenanceId));
            Version++;
            return unit;
        });

    private bool IsBlockedForHold(ReservationId reservationId, Period period, DateTimeOffset now) =>
        _claims.Any(claim => claim.IsValid(now)
                             && claim.Period.Overlaps(period)
                             && !IsCoexistingHold(claim, reservationId, period))
        || HasPlannedMaintenance(period);

    private static bool IsCoexistingHold(Claim claim, ReservationId reservationId, Period period) =>
        !claim.IsFirm && claim.ReservationId == reservationId && claim.Period == period;

    private bool IsClaimed(Period period, DateTimeOffset now, Maintenance? except = null) =>
        _claims.Any(claim => claim.IsValid(now) && claim.Period.Overlaps(period))
        || HasPlannedMaintenance(period, except);

    private bool HasPlannedMaintenance(Period period, Maintenance? except = null) =>
        _maintenances.Any(maintenance => maintenance != except
                                         && maintenance.Status == MaintenanceStatus.Planned
                                         && maintenance.Period.Overlaps(period));

    private Claim? FindClaim(HoldId holdId) => _claims.Find(claim => claim.HoldId == holdId);

    private Either<Refusal, Maintenance> FindPlanned(MaintenanceId maintenanceId)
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
