using FluentAssertions;
using LanguageExt;
using NEvo.Booking.Reservations.Domain;

namespace NEvo.Booking.Tests.Domain;

public class ReservationTests
{
    private static readonly DateTimeOffset Now = new(2027, 1, 10, 23, 30, 0, TimeSpan.Zero);
    private static readonly TimeSpan TimeToConfirm = TimeSpan.FromMinutes(15);
    private static readonly Guid Hold = Guid.NewGuid();

    private static Period Days(int from, int to) =>
        Period.Create(new DateOnly(2027, 1, from), new DateOnly(2027, 1, to)).ShouldSucceed();

    private static Either<Refusal, Reservation> Reserve(Period period) =>
        Reservation.Reserve(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), period, Hold, TimeToConfirm, Now);

    private static Reservation AReservation() => Reserve(Days(20, 25)).ShouldSucceed();

    private static Guid Propose(Reservation reservation, int from = 22, int to = 28)
    {
        var holdId = Guid.NewGuid();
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
        reservation.ProposePeriod(Days(from, 25), Guid.NewGuid(), TimeToConfirm, Now)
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

        var holdId = Guid.NewGuid();
        reservation.ProposePeriod(Days(22, 28), holdId, TimeToConfirm, Now).ShouldSucceed().IsNone.Should().BeTrue();

        reservation.Status.Should().Be(status);
        reservation.Period.Should().Be(Days(20, 25));
        reservation.HoldId.Should().Be(Hold);
        reservation.Proposal.Should().Be(new ProposedPeriod(Days(22, 28), holdId, Now + TimeToConfirm));
    }

    [Fact]
    public void SecondProposal_GivesUpTheFirstOne()
    {
        var reservation = AReservation();
        var first = Propose(reservation);
        var second = Guid.NewGuid();

        var givenUp = reservation.ProposePeriod(Days(12, 14), second, TimeToConfirm, Now).ShouldSucceed();

        Assert.Equal(Option<Guid>.Some(first), givenUp);
        reservation.Proposal!.HoldId.Should().Be(second);
        reservation.HoldId.Should().Be(Hold);
    }

    [Fact]
    public void Confirm_WithoutProposal_ClaimsThePeriod_AndGivesNothingUp()
    {
        var reservation = AReservation();

        var confirmation = reservation.Confirm().ShouldSucceed();

        confirmation.Should().Be(new Confirmation(Hold, Option<Guid>.None));
        reservation.Status.Should().Be(ReservationStatus.Confirmed);
    }

    [Fact]
    public void Confirm_CanBeRepeated()
    {
        var reservation = AReservation();
        reservation.Confirm().ShouldSucceed();

        reservation.Confirm().ShouldSucceed().Should().Be(new Confirmation(Hold, Option<Guid>.None));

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

        var confirmation = reservation.Confirm().ShouldSucceed();

        confirmation.Should().Be(new Confirmation(proposed, Option<Guid>.Some(Hold)));
        reservation.Status.Should().Be(ReservationStatus.Confirmed);
        reservation.Period.Should().Be(Days(22, 28));
        reservation.HoldId.Should().Be(proposed);
        reservation.Proposal.Should().BeNull();
    }

    [Fact]
    public void Cancel_EndsTheReservationAndItsProposal()
    {
        var reservation = AReservation();
        Propose(reservation);

        reservation.Cancel().ShouldSucceed();

        reservation.Status.Should().Be(ReservationStatus.Cancelled);
        reservation.Proposal.Should().BeNull();
    }

    [Fact]
    public void CancelledReservation_CannotChange()
    {
        var reservation = AReservation();
        reservation.Cancel().ShouldSucceed();

        reservation.Cancel().ShouldBeRefused().Code.Should().Be("reservation.cancelled");
        reservation.Confirm().ShouldBeRefused().Should().Be(Refusals.ReservationCancelled);
        reservation.ProposePeriod(Days(22, 28), Guid.NewGuid(), TimeToConfirm, Now)
            .ShouldBeRefused().Should().Be(Refusals.ReservationCancelled);
        reservation.Status.Should().Be(ReservationStatus.Cancelled);
        reservation.Period.Should().Be(Days(20, 25));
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
        reservation.ProposePeriod(Days(10, 25), Guid.NewGuid(), TimeToConfirm, Now).ShouldBeRefused();
        reservation.Version.Should().Be(version);

        reservation.Cancel().ShouldSucceed();
        version = reservation.Version;
        reservation.Cancel().ShouldBeRefused();
        reservation.Confirm().ShouldBeRefused();
        reservation.ProposePeriod(Days(22, 28), Guid.NewGuid(), TimeToConfirm, Now).ShouldBeRefused();

        reservation.Version.Should().Be(version);
    }

    [Fact]
    public void VersionConflict_HasAStableCode() =>
        Refusals.ReservationChangedMeanwhile.Code.Should().Be("reservation.changed-meanwhile");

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

        reservation.WithdrawProposal().ShouldSucceed().Equals(Prelude.Some(holdId)).Should().BeTrue();

        reservation.Proposal.Should().BeNull();
        (reservation.Status, reservation.Period, reservation.HoldId).Should().Be((ReservationStatus.Confirmed, Days(20, 25), Hold));
        reservation.Version.Should().Be(version + 1);
    }

    [Fact]
    public void Withdrawing_WithoutAProposal_ChangesNothing()
    {
        var reservation = AReservation();
        var version = reservation.Version;

        reservation.WithdrawProposal().ShouldSucceed().IsNone.Should().BeTrue();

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
