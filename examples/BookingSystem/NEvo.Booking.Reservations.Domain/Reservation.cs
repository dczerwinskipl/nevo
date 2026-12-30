using static LanguageExt.Prelude;

namespace NEvo.Booking.Reservations.Domain;

public enum ReservationStatus
{
    Pending,
    Confirmed,
    Cancelled
}

/// <summary>A changed period that is not confirmed yet, with its own hold on the room.</summary>
/// <param name="ConfirmBy">For display and for the list of overdue ones: only Availability decides whether a hold is valid.</param>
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

    /// <summary>Until when a pending reservation waits for its confirmation. For display.</summary>
    public DateTimeOffset ConfirmBy { get; private set; }

    public ReservationStatus Status { get; private set; } = ReservationStatus.Pending;

    public ProposedPeriod? Proposal { get; private set; }

    /// <summary>Raised by every change, so that of two simultaneous writers one can be made to fail.</summary>
    public int Version { get; private set; }

    public static Either<Refusal, Reservation> Reserve(
        ReservationId id, HotelId hotelId, RoomId roomId, Period period, HoldId holdId, TimeSpan timeToConfirm, DateTimeOffset now) =>
        period.StartsAfter(now)
            ? new Reservation(id, hotelId, roomId, period, holdId, now + timeToConfirm)
            : Refusals.PeriodNotInFuture;

    /// <summary>Proposes another period. The status and the period stay until it is confirmed. An earlier proposal is given up.</summary>
    public Either<Refusal, Unit> ProposePeriod(Period period, HoldId holdId, TimeSpan timeToConfirm, DateTimeOffset now) =>
        EnsureNotCancelled().Bind<Unit>(_ =>
        {
            if (!period.StartsAfter(now))
            {
                return Refusals.PeriodNotInFuture;
            }

            if (Proposal is { } earlier)
            {
                Raise(new HoldGivenUp(Id, earlier.HoldId));
            }

            Proposal = new ProposedPeriod(period, holdId, now + timeToConfirm);
            Version++;
            return unit;
        });

    /// <summary>
    /// Takes over the proposed period, if there is one, and gives up the old one. Confirming a confirmed reservation succeeds again.
    /// </summary>
    public Either<Refusal, Unit> Confirm() =>
        EnsureNotCancelled().Map(_ =>
        {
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
            Version++;
            return unit;
        });

    /// <summary>Gives up the proposed period. The status and the period stay. Without a proposal nothing happens.</summary>
    public Either<Refusal, Unit> WithdrawProposal() =>
        EnsureNotCancelled().Map(_ =>
        {
            if (Proposal is { } proposal)
            {
                Raise(new HoldGivenUp(Id, proposal.HoldId));
                Proposal = null;
                Version++;
            }

            return unit;
        });

    /// <summary>Cancels for good, which gives up every hold.</summary>
    public Either<Refusal, Unit> Cancel() =>
        EnsureNotCancelled().Map(_ =>
        {
            Raise(new HoldGivenUp(Id, HoldId));
            if (Proposal is { } proposal)
            {
                Raise(new HoldGivenUp(Id, proposal.HoldId));
            }

            Raise(new Cancelled(Id));
            Status = ReservationStatus.Cancelled;
            Proposal = null;
            Version++;
            return unit;
        });

    /// <summary>Whether the time to confirm the reservation or its proposal is over.</summary>
    public bool IsOverdue(DateTimeOffset now) =>
        (Status == ReservationStatus.Pending && ConfirmBy <= now)
        || (Proposal is { } proposal && proposal.ConfirmBy <= now);

    private Either<Refusal, Unit> EnsureNotCancelled() =>
        Status == ReservationStatus.Cancelled ? Refusals.ReservationCancelled : unit;
}
