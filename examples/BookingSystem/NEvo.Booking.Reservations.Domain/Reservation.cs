using System.Linq.Expressions;
using static LanguageExt.Prelude;

namespace NEvo.Booking.Reservations.Domain;

public enum ReservationStatus
{
    Pending,
    Confirmed,
    Cancelled
}

/// <summary>A changed period that is not confirmed yet, with its own hold on the room.</summary>
/// <param name="ConfirmBy">For display, the list of overdue ones, and rejecting a proposal of the same days while its hold may still be valid; Availability remains authoritative on expiry.</param>
public sealed record ProposedPeriod(Period Period, HoldId HoldId, DateTimeOffset ConfirmBy)
{
    // For persistence, which cannot pass a period to a constructor.
    private ProposedPeriod()
        : this(null!, default, default)
    {
    }
}

/// <summary>A reservation of one room. A cancelled one cannot change.</summary>
public sealed class Reservation : AggregateRoot<ReservationId>
{
    private Reservation(ReservationId id, HotelId hotelId, RoomId roomId, Period period, HoldId holdId, DateTimeOffset confirmBy)
        : base(id)
    {
        HotelId = hotelId;
        RoomId = roomId;
        Period = period;
        HoldId = holdId;
        ConfirmBy = confirmBy;
    }

    // For persistence, which cannot pass a period to a constructor.
    private Reservation()
    {
        Period = null!;
    }

    public HotelId HotelId { get; private set; }

    public RoomId RoomId { get; private set; }

    public Period Period { get; private set; }

    /// <summary>The hold of <see cref="Period"/>.</summary>
    public HoldId HoldId { get; private set; }

    /// <summary>Until when a pending reservation waits for its confirmation. Used for display, overdue checks, and rejecting a proposal of the same days while its hold may still be valid.</summary>
    public DateTimeOffset ConfirmBy { get; private set; }

    public ReservationStatus Status { get; private set; } = ReservationStatus.Pending;

    public ProposedPeriod? Proposal { get; private set; }

    public static Either<Refusal, Reservation> Reserve(
        ReservationId id, HotelId hotelId, RoomId roomId, Period period, HoldId holdId, TimeSpan timeToConfirm, DateTimeOffset now) =>
        period.StartsAfter(now)
            ? new Reservation(id, hotelId, roomId, period, holdId, now + timeToConfirm)
            : Refusals.PeriodNotInFuture;

    /// <summary>
    /// Makes a new reservation of the same room and period, with its own hold and time to confirm, and cancels this one. Only a
    /// reservation that waits for its confirmation, without proposed dates, can be reserved again.
    /// </summary>
    public Either<Refusal, Reservation> ReserveAgain(
        ReservationId newId, HoldId holdId, TimeSpan timeToConfirm, DateTimeOffset now) =>
        Status != ReservationStatus.Pending || Proposal is not null
            ? Refusals.ReservationNotWaiting
            : Reserve(newId, HotelId, RoomId, Period, holdId, timeToConfirm, now)
                .Bind(next => Cancel().Map(_ => next));

    /// <summary>Proposes another period. The status and the period stay until it is confirmed. An earlier proposal is given up.</summary>
    public Either<Refusal, Unit> ProposePeriod(Period period, HoldId holdId, TimeSpan timeToConfirm, DateTimeOffset now)
    {
        if (Status == ReservationStatus.Cancelled)
        {
            return Refusals.ReservationCancelled;
        }

        if (!period.StartsAfter(now))
        {
            return Refusals.PeriodNotInFuture;
        }

        if (IsHeld(period, now))
        {
            return Refusals.RoomNotAvailable;
        }

        if (Proposal is { } earlier)
        {
            Raise(new HoldGivenUp(Id, earlier.HoldId));
        }

        Proposal = new ProposedPeriod(period, holdId, now + timeToConfirm);
        return unit;
    }

    /// <summary>
    /// Takes over the proposed period, if there is one, and gives up the old one. Confirming a confirmed reservation succeeds again.
    /// </summary>
    public Either<Refusal, Unit> Confirm()
    {
        if (Status == ReservationStatus.Cancelled)
        {
            return Refusals.ReservationCancelled;
        }

        if (Status == ReservationStatus.Confirmed && Proposal is null)
        {
            return unit;
        }

        if (Proposal is { } proposal)
        {
            Raise(new HoldGivenUp(Id, HoldId));
            Period = proposal.Period;
            HoldId = proposal.HoldId;
            Proposal = null;
        }

        Status = ReservationStatus.Confirmed;
        return unit;
    }

    /// <summary>Gives up the proposed period. The status and the period stay. Without a proposal nothing happens.</summary>
    public Either<Refusal, Unit> WithdrawProposal()
    {
        if (Status == ReservationStatus.Cancelled)
        {
            return Refusals.ReservationCancelled;
        }

        if (Proposal is { } proposal)
        {
            Raise(new HoldGivenUp(Id, proposal.HoldId));
            Proposal = null;
        }

        return unit;
    }

    /// <summary>Cancels for good, which gives up every hold.</summary>
    public Either<Refusal, Unit> Cancel()
    {
        if (Status == ReservationStatus.Cancelled)
        {
            return Refusals.ReservationCancelled;
        }

        // No HoldGivenUp: "cancelled" already says that every hold is given up.
        Raise(new Cancelled(Id));
        Status = ReservationStatus.Cancelled;
        Proposal = null;
        return unit;
    }

    /// <summary>
    /// The rule "overdue": the time to confirm the reservation or its proposal is over. An expression, so that a list can ask a
    /// database the same question that <see cref="IsOverdue"/> asks one reservation.
    /// </summary>
    public static Expression<Func<Reservation, bool>> OverdueAt(DateTimeOffset now) =>
        reservation => (reservation.Status == ReservationStatus.Pending && reservation.ConfirmBy <= now)
                       || (reservation.Proposal != null && reservation.Proposal.ConfirmBy <= now);

    /// <summary>Whether this reservation is <see cref="OverdueAt">overdue</see>.</summary>
    public bool IsOverdue(DateTimeOffset now) => OverdueAt(now).Compile()(this);

    private bool IsHeld(Period period, DateTimeOffset now) =>
        (period == Period && (Status == ReservationStatus.Confirmed || ConfirmBy > now))
        || (Proposal is { } proposal && proposal.Period == period && proposal.ConfirmBy > now);
}
