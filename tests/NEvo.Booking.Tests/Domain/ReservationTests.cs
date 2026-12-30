using FluentAssertions;
using LanguageExt;
using NEvo.Booking.Reservations.Domain;
using NEvo.Ddd;

namespace NEvo.Booking.Tests.Domain;

public class ReservationTests
{
    private static readonly DateTimeOffset Now = new(2027, 1, 10, 23, 30, 0, TimeSpan.Zero);
    private static readonly TimeSpan TimeToConfirm = TimeSpan.FromMinutes(15);
    private static readonly HoldId Hold = new(Guid.NewGuid());

    private static Period Days(int from, int to) =>
        Period.Create(new DateOnly(2027, 1, from), new DateOnly(2027, 1, to)).ShouldSucceed();

    private static Either<Refusal, Reservation> Reserve(Period period) =>
        Reservation.Reserve(
            new ReservationId(Guid.NewGuid()), new HotelId(Guid.NewGuid()), new RoomId(Guid.NewGuid()), period, Hold, TimeToConfirm, Now);

    private static Reservation AReservation() => Reserve(Days(20, 25)).ShouldSucceed();

    private static HoldId NewHold() => new(Guid.NewGuid());

    // As a handler does after each command, so that a test sees only the events of what it does next.
    private static void Dispatched(Reservation reservation) => ((IDomainEventSource)reservation).TakeDomainEvents();

    private static HoldId Propose(Reservation reservation, int from = 22, int to = 28)
    {
        var holdId = NewHold();
        reservation.ProposePeriod(Days(from, to), holdId, TimeToConfirm, Now).ShouldSucceed();
        return holdId;
    }

    [Fact]
    public void NewReservation_IsPending_ForALimitedTime()
    {
        var reservation = AReservation();

        reservation.Status.Should().Be(ReservationStatus.Pending);
        reservation.HoldId.Should().Be(Hold);
        reservation.ConfirmBy.Should().Be(Now + TimeToConfirm);
        reservation.Proposal.Should().BeNull();
    }

    [Theory]
    [InlineData(9)]
    [InlineData(10)]
    public void Period_ThatDoesNotStartInTheFuture_IsRefused(int from)
    {
        Reserve(Days(from, 25)).ShouldBeRefused().Code.Should().Be("reservation.period-not-in-future");

        var reservation = AReservation();
        reservation.ProposePeriod(Days(from, 25), NewHold(), TimeToConfirm, Now)
            .ShouldBeRefused().Should().Be(Refusals.PeriodNotInFuture);
        reservation.Proposal.Should().BeNull();
    }

    [Fact]
    public void Period_MayStartTomorrow() => Reserve(Days(11, 12)).ShouldSucceed();

    [Fact]
    public void Period_EndsAfterItStarts() =>
        Period.Create(new DateOnly(2027, 1, 20), new DateOnly(2027, 1, 20)).ShouldBeRefused().Code.Should().Be("period.invalid");

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Proposal_LeavesStatusAndPeriod(bool confirmed)
    {
        var reservation = AReservation();
        if (confirmed)
        {
            reservation.Confirm().ShouldSucceed();
        }

        var status = reservation.Status;

        var holdId = NewHold();
        reservation.ProposePeriod(Days(22, 28), holdId, TimeToConfirm, Now).ShouldSucceed();

        reservation.Status.Should().Be(status);
        reservation.Period.Should().Be(Days(20, 25));
        reservation.HoldId.Should().Be(Hold);
        reservation.Proposal.Should().Be(new ProposedPeriod(Days(22, 28), holdId, Now + TimeToConfirm));
        reservation.DomainEvents.Should().BeEmpty();
    }

    [Fact]
    public void SecondProposal_GivesUpTheFirstOne()
    {
        var reservation = AReservation();
        var first = Propose(reservation);
        var second = NewHold();

        reservation.ProposePeriod(Days(12, 14), second, TimeToConfirm, Now).ShouldSucceed();

        reservation.DomainEvents.Should().Equal(new HoldGivenUp(reservation.Id, first));
        reservation.Proposal!.HoldId.Should().Be(second);
        reservation.HoldId.Should().Be(Hold);
    }

    [Fact]
    public void Confirm_WithoutProposal_ClaimsThePeriod_AndGivesNothingUp()
    {
        var reservation = AReservation();

        reservation.Confirm().ShouldSucceed();

        reservation.HoldId.Should().Be(Hold);
        reservation.DomainEvents.Should().BeEmpty();
        reservation.Status.Should().Be(ReservationStatus.Confirmed);
    }

    [Fact]
    public void Confirm_CanBeRepeated()
    {
        var reservation = AReservation();
        reservation.Confirm().ShouldSucceed();

        reservation.Confirm().ShouldSucceed();

        reservation.HoldId.Should().Be(Hold);
        reservation.DomainEvents.Should().BeEmpty();
        reservation.Status.Should().Be(ReservationStatus.Confirmed);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Confirm_WithProposal_TakesItOver_AndGivesUpTheOldPeriod(bool confirmed)
    {
        var reservation = AReservation();
        if (confirmed)
        {
            reservation.Confirm().ShouldSucceed();
        }

        var proposed = Propose(reservation);

        reservation.Confirm().ShouldSucceed();

        reservation.DomainEvents.Should().Equal(new HoldGivenUp(reservation.Id, Hold));
        reservation.Status.Should().Be(ReservationStatus.Confirmed);
        reservation.Period.Should().Be(Days(22, 28));
        reservation.HoldId.Should().Be(proposed);
        reservation.Proposal.Should().BeNull();
    }

    [Fact]
    public void Cancel_EndsTheReservationAndItsProposal()
    {
        var reservation = AReservation();
        var proposed = Propose(reservation);

        reservation.Cancel().ShouldSucceed();

        reservation.DomainEvents.Should().Equal(
            new HoldGivenUp(reservation.Id, Hold), new HoldGivenUp(reservation.Id, proposed), new Cancelled(reservation.Id));

        reservation.Status.Should().Be(ReservationStatus.Cancelled);
        reservation.Proposal.Should().BeNull();
    }

    [Fact]
    public void CancelledReservation_CannotChange()
    {
        var reservation = AReservation();
        reservation.Cancel().ShouldSucceed();
        Dispatched(reservation);

        reservation.Cancel().ShouldBeRefused().Code.Should().Be("reservation.cancelled");
        reservation.Confirm().ShouldBeRefused().Should().Be(Refusals.ReservationCancelled);
        reservation.ProposePeriod(Days(22, 28), NewHold(), TimeToConfirm, Now)
            .ShouldBeRefused().Should().Be(Refusals.ReservationCancelled);
        reservation.Status.Should().Be(ReservationStatus.Cancelled);
        reservation.Period.Should().Be(Days(20, 25));
        reservation.DomainEvents.Should().BeEmpty();
    }

    [Fact]
    public void Cancel_WithoutAProposal_GivesUpItsOneHold()
    {
        var reservation = AReservation();

        reservation.Cancel().ShouldSucceed();

        reservation.DomainEvents.Should().Equal(new HoldGivenUp(reservation.Id, Hold), new Cancelled(reservation.Id));
    }

    [Fact]
    public void EveryChange_RaisesTheVersion()
    {
        var reservation = AReservation();
        var version = reservation.Version;

        reservation.Confirm().ShouldSucceed();
        reservation.Version.Should().Be(++version);
        Propose(reservation);
        reservation.Version.Should().Be(++version);
        Propose(reservation, 12, 14);
        reservation.Version.Should().Be(++version);
        reservation.Confirm().ShouldSucceed();
        reservation.Version.Should().Be(++version);
        reservation.Cancel().ShouldSucceed();
        reservation.Version.Should().Be(++version);
    }

    [Fact]
    public void RefusedOrRepeatedOperation_DoesNotRaiseTheVersion()
    {
        var reservation = AReservation();
        reservation.Confirm().ShouldSucceed();
        var version = reservation.Version;

        reservation.Confirm().ShouldSucceed();
        reservation.ProposePeriod(Days(10, 25), NewHold(), TimeToConfirm, Now).ShouldBeRefused();
        reservation.Version.Should().Be(version);

        reservation.Cancel().ShouldSucceed();
        version = reservation.Version;
        reservation.Cancel().ShouldBeRefused();
        reservation.Confirm().ShouldBeRefused();
        reservation.ProposePeriod(Days(22, 28), NewHold(), TimeToConfirm, Now).ShouldBeRefused();

        reservation.Version.Should().Be(version);
    }

    [Fact]
    public void PendingReservation_IsOverdue_FromTheEndOfItsTime()
    {
        var reservation = AReservation();

        reservation.IsOverdue(Now + TimeToConfirm - TimeSpan.FromTicks(1)).Should().BeFalse();
        reservation.IsOverdue(Now + TimeToConfirm).Should().BeTrue();
    }

    [Fact]
    public void ConfirmedReservation_IsOverdue_OnlyThroughItsProposal()
    {
        var reservation = AReservation();
        reservation.Confirm().ShouldSucceed();
        reservation.IsOverdue(Now.AddDays(1)).Should().BeFalse();

        Propose(reservation);

        reservation.IsOverdue(Now).Should().BeFalse();
        reservation.IsOverdue(Now + TimeToConfirm).Should().BeTrue();
    }

    [Fact]
    public void CancelledReservation_IsNotOverdue()
    {
        var reservation = AReservation();
        reservation.Cancel().ShouldSucceed();

        reservation.IsOverdue(Now.AddDays(1)).Should().BeFalse();
    }

    [Fact]
    public void Withdrawing_GivesUpTheProposal_AndKeepsStatusAndPeriod()
    {
        var reservation = AReservation();
        reservation.Confirm().ShouldSucceed();
        var holdId = Propose(reservation);
        var version = reservation.Version;

        reservation.WithdrawProposal().ShouldSucceed();

        reservation.DomainEvents.Should().Equal(new HoldGivenUp(reservation.Id, holdId));
        reservation.Proposal.Should().BeNull();
        (reservation.Status, reservation.Period, reservation.HoldId).Should().Be((ReservationStatus.Confirmed, Days(20, 25), Hold));
        reservation.Version.Should().Be(version + 1);
    }

    [Fact]
    public void Withdrawing_WithoutAProposal_ChangesNothing()
    {
        var reservation = AReservation();
        var version = reservation.Version;

        reservation.WithdrawProposal().ShouldSucceed();

        reservation.DomainEvents.Should().BeEmpty();
        reservation.Version.Should().Be(version);
    }

    [Fact]
    public void ACancelledReservation_RefusesToWithdraw()
    {
        var reservation = AReservation();
        reservation.Cancel().ShouldSucceed();

        reservation.WithdrawProposal().ShouldBeRefused().Should().Be(Refusals.ReservationCancelled);
    }
}
