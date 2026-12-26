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
public sealed record ProposedPeriod(Period Period, Guid HoldId, DateTimeOffset ConfirmBy)
{
    // For persistence, which cannot pass a period to a constructor.
    private ProposedPeriod()
        : this(null!, default, default)
    {
    }
}

/// <param name="HoldId">The claim to make firm.</param>
/// <param name="GivenUpHoldId">The claim of the old period, when a proposed one took its place.</param>
public sealed record Confirmation(Guid HoldId, Option<Guid> GivenUpHoldId);

/// <summary>A reservation of one room. A cancelled one cannot change.</summary>
public sealed class Reservation
{
    private Reservation(Guid id, Guid hotelId, Guid roomId, Period period, Guid holdId, DateTimeOffset confirmBy)
    {
        Id = id;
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

    public Guid Id { get; private set; }

    public Guid HotelId { get; private set; }

    public Guid RoomId { get; private set; }

    public Period Period { get; private set; }

    /// <summary>The hold of <see cref="Period"/>.</summary>
    public Guid HoldId { get; private set; }

    /// <summary>Until when a pending reservation waits for its confirmation. For display.</summary>
    public DateTimeOffset ConfirmBy { get; private set; }

    public ReservationStatus Status { get; private set; } = ReservationStatus.Pending;

    public ProposedPeriod? Proposal { get; private set; }

    /// <summary>Raised by every change, so that of two simultaneous writers one can be made to fail.</summary>
    public int Version { get; private set; }

    public static Either<Refusal, Reservation> Reserve(
        Guid id, Guid hotelId, Guid roomId, Period period, Guid holdId, TimeSpan timeToConfirm, DateTimeOffset now) =>
        period.StartsAfter(now)
            ? new Reservation(id, hotelId, roomId, period, holdId, now + timeToConfirm)
            : Refusals.PeriodNotInFuture;

    /// <summary>Proposes another period. The status and the period stay until it is confirmed.</summary>
    /// <returns>The hold of an earlier proposal, which is given up.</returns>
    public Either<Refusal, Option<Guid>> ProposePeriod(Period period, Guid holdId, TimeSpan timeToConfirm, DateTimeOffset now) =>
        EnsureNotCancelled().Bind<Option<Guid>>(_ =>
        {
            if (!period.StartsAfter(now))
            {
                return Refusals.PeriodNotInFuture;
            }

            var givenUp = Optional(Proposal).Map(earlier => earlier.HoldId);
            Proposal = new ProposedPeriod(period, holdId, now + timeToConfirm);
            Version++;
            return givenUp;
        });

    /// <summary>Takes over the proposed period, if there is one. Confirming a confirmed reservation succeeds again.</summary>
    public Either<Refusal, Confirmation> Confirm() =>
        EnsureNotCancelled().Map(_ =>
        {
            if (Status == ReservationStatus.Confirmed && Proposal is null)
            {
                return new Confirmation(HoldId, None);
            }

            Option<Guid> givenUp = None;
            if (Proposal is { } proposal)
            {
                givenUp = HoldId;
                Period = proposal.Period;
                HoldId = proposal.HoldId;
                Proposal = null;
            }

            Status = ReservationStatus.Confirmed;
            Version++;
            return new Confirmation(HoldId, givenUp);
        });

    /// <summary>Gives up the proposed period. The status and the period stay. Without a proposal nothing happens.</summary>
    /// <returns>The hold of the proposal, which is given up.</returns>
    public Either<Refusal, Option<Guid>> WithdrawProposal() =>
        EnsureNotCancelled().Map(_ =>
        {
            var givenUp = Optional(Proposal).Map(proposal => proposal.HoldId);
            if (Proposal is not null)
            {
                Proposal = null;
                Version++;
            }

            return givenUp;
        });

    public Either<Refusal, Unit> Cancel() =>
        EnsureNotCancelled().Map(_ =>
        {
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
