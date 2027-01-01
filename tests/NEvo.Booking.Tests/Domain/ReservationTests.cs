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
    public void Reserve_FuturePeriod_IsPendingForALimitedTime()
    {
        // Act
        var reservation = AReservation();

        // Assert
        reservation.Status.Should().Be(ReservationStatus.Pending);
        reservation.HoldId.Should().Be(Hold);
        reservation.ConfirmBy.Should().Be(Now + TimeToConfirm);
        reservation.Proposal.Should().BeNull();
    }

    [Theory]
    [InlineData(9)]
    [InlineData(10)]
    public void Reservation_PeriodNotStartingInTheFuture_IsRefused(int from)
    {
        // Act & Assert
        Reserve(Days(from, 25)).ShouldBeRefused().Code.Should().Be("reservation.period-not-in-future");

        var reservation = AReservation();
        reservation.ProposePeriod(Days(from, 25), NewHold(), TimeToConfirm, Now)
            .ShouldBeRefused().Should().Be(Refusals.PeriodNotInFuture);
        reservation.Proposal.Should().BeNull();
    }

    [Fact]
    public void Reserve_PeriodStartingTomorrow_IsAccepted()
    {
        // Act & Assert
        Reserve(Days(11, 12)).ShouldSucceed();
    }

    [Fact]
    public void PeriodCreate_EndOnTheStartDay_IsRefused()
    {
        // Act & Assert
        Period.Create(new DateOnly(2027, 1, 20), new DateOnly(2027, 1, 20)).ShouldBeRefused().Code.Should().Be("period.invalid");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ProposePeriod_PendingOrConfirmed_LeavesStatusAndPeriod(bool confirmed)
    {
        // Arrange
        var reservation = AReservation();
        if (confirmed)
        {
            reservation.Confirm().ShouldSucceed();
        }

        var status = reservation.Status;

        // Act
        var holdId = NewHold();
        reservation.ProposePeriod(Days(22, 28), holdId, TimeToConfirm, Now).ShouldSucceed();

        // Assert
        reservation.Status.Should().Be(status);
        reservation.Period.Should().Be(Days(20, 25));
        reservation.HoldId.Should().Be(Hold);
        reservation.Proposal.Should().Be(new ProposedPeriod(Days(22, 28), holdId, Now + TimeToConfirm));
        reservation.DomainEvents.Should().BeEmpty();
    }

    [Fact]
    public void ProposePeriod_WithAnEarlierProposal_GivesUpTheEarlierOne()
    {
        // Arrange
        var reservation = AReservation();
        var first = Propose(reservation);
        var second = NewHold();

        // Act
        reservation.ProposePeriod(Days(12, 14), second, TimeToConfirm, Now).ShouldSucceed();

        // Assert
        reservation.DomainEvents.Should().Equal(new HoldGivenUp(reservation.Id, first));
        reservation.Proposal!.HoldId.Should().Be(second);
        reservation.HoldId.Should().Be(Hold);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ProposePeriod_SameDaysAsCurrentPeriodBeforeExpiry_IsRefusedAsNotAvailable(bool confirmed)
    {
        // Arrange
        var reservation = AReservation();
        if (confirmed)
        {
            reservation.Confirm().ShouldSucceed();
        }

        var oneTickBeforeEnd = Now + TimeToConfirm - TimeSpan.FromTicks(1);

        // Act
        var refused = reservation.ProposePeriod(Days(20, 25), NewHold(), TimeToConfirm, oneTickBeforeEnd).ShouldBeRefused();

        // Assert
        refused.Should().Be(Refusals.RoomNotAvailable);
        refused.Code.Should().Be("room.not-available");
        reservation.Proposal.Should().BeNull();
        reservation.DomainEvents.Should().BeEmpty();
    }

    [Fact]
    public void ProposePeriod_SameDaysAsExpiredPendingPeriod_IsAccepted()
    {
        // Arrange
        var reservation = AReservation();
        var atExpiry = Now + TimeToConfirm;
        var nextHold = NewHold();

        // Act
        reservation.ProposePeriod(Days(20, 25), nextHold, TimeToConfirm, atExpiry).ShouldSucceed();

        // Assert
        reservation.Proposal.Should().Be(new ProposedPeriod(Days(20, 25), nextHold, atExpiry + TimeToConfirm));
        reservation.DomainEvents.Should().BeEmpty();
    }

    [Fact]
    public void ProposePeriod_SameDaysAsExistingProposalBeforeExpiry_IsRefusedAsNotAvailable()
    {
        // Arrange
        var reservation = AReservation();
        var earlier = Propose(reservation, 22, 28);
        var oneTickBeforeEnd = Now + TimeToConfirm - TimeSpan.FromTicks(1);

        // Act
        var refused = reservation.ProposePeriod(Days(22, 28), NewHold(), TimeToConfirm, oneTickBeforeEnd).ShouldBeRefused();

        // Assert
        refused.Should().Be(Refusals.RoomNotAvailable);
        refused.Code.Should().Be("room.not-available");
        reservation.Proposal!.HoldId.Should().Be(earlier);
        reservation.DomainEvents.Should().BeEmpty();
    }

    [Fact]
    public void ProposePeriod_SameDaysAsExpiredProposal_IsAcceptedAndGivesUpEarlierHold()
    {
        // Arrange
        var reservation = AReservation();
        var earlier = Propose(reservation, 22, 28);
        var atExpiry = Now + TimeToConfirm;
        var nextHold = NewHold();

        // Act
        reservation.ProposePeriod(Days(22, 28), nextHold, TimeToConfirm, atExpiry).ShouldSucceed();

        // Assert
        reservation.Proposal.Should().Be(new ProposedPeriod(Days(22, 28), nextHold, atExpiry + TimeToConfirm));
        reservation.DomainEvents.Should().Equal(new HoldGivenUp(reservation.Id, earlier));
    }

    [Fact]
    public void Confirm_WithoutProposal_GivesNothingUp()
    {
        // Arrange
        var reservation = AReservation();

        // Act
        reservation.Confirm().ShouldSucceed();

        // Assert
        reservation.HoldId.Should().Be(Hold);
        reservation.DomainEvents.Should().BeEmpty();
        reservation.Status.Should().Be(ReservationStatus.Confirmed);
    }

    [Fact]
    public void Confirm_Repeated_Succeeds()
    {
        // Arrange
        var reservation = AReservation();
        reservation.Confirm().ShouldSucceed();

        // Act
        reservation.Confirm().ShouldSucceed();

        // Assert
        reservation.HoldId.Should().Be(Hold);
        reservation.DomainEvents.Should().BeEmpty();
        reservation.Status.Should().Be(ReservationStatus.Confirmed);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Confirm_WithProposal_TakesItOverAndGivesUpTheOldPeriod(bool confirmed)
    {
        // Arrange
        var reservation = AReservation();
        if (confirmed)
        {
            reservation.Confirm().ShouldSucceed();
        }

        var proposed = Propose(reservation);

        // Act
        reservation.Confirm().ShouldSucceed();

        // Assert
        reservation.DomainEvents.Should().Equal(new HoldGivenUp(reservation.Id, Hold));
        reservation.Status.Should().Be(ReservationStatus.Confirmed);
        reservation.Period.Should().Be(Days(22, 28));
        reservation.HoldId.Should().Be(proposed);
        reservation.Proposal.Should().BeNull();
    }

    [Fact]
    public void Cancel_WithAProposal_EndsBoth()
    {
        // Arrange
        var reservation = AReservation();
        Propose(reservation);

        // Act
        reservation.Cancel().ShouldSucceed();

        // Assert
        reservation.DomainEvents.Should().Equal(new Cancelled(reservation.Id));
        reservation.Status.Should().Be(ReservationStatus.Cancelled);
        reservation.Proposal.Should().BeNull();
    }

    [Fact]
    public void Reservation_Cancelled_RefusesEveryChange()
    {
        // Arrange
        var reservation = AReservation();
        reservation.Cancel().ShouldSucceed();
        Dispatched(reservation);

        // Act & Assert
        reservation.Cancel().ShouldBeRefused().Code.Should().Be("reservation.cancelled");
        reservation.Confirm().ShouldBeRefused().Should().Be(Refusals.ReservationCancelled);
        reservation.ProposePeriod(Days(22, 28), NewHold(), TimeToConfirm, Now)
            .ShouldBeRefused().Should().Be(Refusals.ReservationCancelled);
        reservation.Status.Should().Be(ReservationStatus.Cancelled);
        reservation.Period.Should().Be(Days(20, 25));
        reservation.DomainEvents.Should().BeEmpty();
    }

    [Fact]
    public void Cancel_WithoutAProposal_RaisesOnlyCancelled()
    {
        // Arrange
        var reservation = AReservation();

        // Act
        reservation.Cancel().ShouldSucceed();

        // Assert
        reservation.DomainEvents.Should().Equal(new Cancelled(reservation.Id));
    }

    [Fact]
    public void Version_EveryChange_GetsANewToken()
    {
        // Arrange
        var reservation = AReservation();
        var version = reservation.Version;

        // Act & Assert
        reservation.Confirm().ShouldSucceed();
        reservation.Version.Should().NotBe(version);
        version = reservation.Version;
        Propose(reservation);
        reservation.Version.Should().NotBe(version);
        version = reservation.Version;
        Propose(reservation, 12, 14);
        reservation.Version.Should().NotBe(version);
        version = reservation.Version;
        reservation.Confirm().ShouldSucceed();
        reservation.Version.Should().NotBe(version);
        version = reservation.Version;
        reservation.Cancel().ShouldSucceed();
        reservation.Version.Should().NotBe(version);
    }

    [Fact]
    public void Version_RefusedOrRepeatedOperation_IsNotRaised()
    {
        // Arrange
        var reservation = AReservation();
        reservation.Confirm().ShouldSucceed();
        var version = reservation.Version;

        // Act & Assert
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
    public void IsOverdue_PendingReservation_IsTrueFromTheEndOfItsTime()
    {
        // Arrange
        var reservation = AReservation();

        // Act & Assert
        reservation.IsOverdue(Now + TimeToConfirm - TimeSpan.FromTicks(1)).Should().BeFalse();
        reservation.IsOverdue(Now + TimeToConfirm).Should().BeTrue();
    }

    [Fact]
    public void IsOverdue_ConfirmedReservation_FollowsOnlyItsProposal()
    {
        // Arrange
        var reservation = AReservation();
        reservation.Confirm().ShouldSucceed();

        // Act & Assert
        reservation.IsOverdue(Now.AddDays(1)).Should().BeFalse();

        Propose(reservation);

        reservation.IsOverdue(Now).Should().BeFalse();
        reservation.IsOverdue(Now + TimeToConfirm).Should().BeTrue();
    }

    [Fact]
    public void IsOverdue_CancelledReservation_IsFalse()
    {
        // Arrange
        var reservation = AReservation();
        reservation.Cancel().ShouldSucceed();

        // Act & Assert
        reservation.IsOverdue(Now.AddDays(1)).Should().BeFalse();
    }

    [Fact]
    public void WithdrawProposal_WithAProposal_KeepsStatusAndPeriod()
    {
        // Arrange
        var reservation = AReservation();
        reservation.Confirm().ShouldSucceed();
        var holdId = Propose(reservation);
        var version = reservation.Version;

        // Act
        reservation.WithdrawProposal().ShouldSucceed();

        // Assert
        reservation.DomainEvents.Should().Equal(new HoldGivenUp(reservation.Id, holdId));
        reservation.Proposal.Should().BeNull();
        (reservation.Status, reservation.Period, reservation.HoldId).Should().Be((ReservationStatus.Confirmed, Days(20, 25), Hold));
        reservation.Version.Should().NotBe(version);
    }

    [Fact]
    public void WithdrawProposal_WithoutAProposal_ChangesNothing()
    {
        // Arrange
        var reservation = AReservation();
        var version = reservation.Version;

        // Act
        reservation.WithdrawProposal().ShouldSucceed();

        // Assert
        reservation.DomainEvents.Should().BeEmpty();
        reservation.Version.Should().Be(version);
    }

    [Fact]
    public void WithdrawProposal_CancelledReservation_IsRefused()
    {
        // Arrange
        var reservation = AReservation();
        reservation.Cancel().ShouldSucceed();

        // Act & Assert
        reservation.WithdrawProposal().ShouldBeRefused().Should().Be(Refusals.ReservationCancelled);
    }
}
