using FluentAssertions;
using NEvo.Booking.Availability.Domain;
using NEvo.Ddd;

namespace NEvo.Booking.Tests.Domain;

public class AvailabilityRoomTests
{
    private static readonly DateTimeOffset Now = new(2027, 1, 10, 12, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan Duration = TimeSpan.FromMinutes(15);
    private static readonly HotelId HotelId = new(Guid.NewGuid());

    private readonly Room _room = Room.Register(new RoomId(Guid.NewGuid()), HotelId);
    private readonly ReservationId _reservation = AReservation();

    private static ReservationId AReservation() => new(Guid.NewGuid());

    private static HoldId NewHold() => new(Guid.NewGuid());

    private static MaintenanceId NewMaintenance() => new(Guid.NewGuid());

    private static Period Days(int from, int to) =>
        Period.Create(new DateOnly(2027, 2, from), new DateOnly(2027, 2, to)).ShouldSucceed();

    [Fact]
    public void Hold_SameRawIdForTwoReservations_OnlyBlocksTheFirstPeriod()
    {
        // D-5: Availability treats the id alone as the identity of a hold.
        var id = AHold();
        _room.Hold(id, AReservation(), HotelId, Days(20, 25), Duration, Now).ShouldSucceed();
        _room.IsFree(Days(20, 25), Now).Should().BeTrue();
    }

    [Fact]
    public void Hold_SameReservationAndIdenticalDaysWithOpenHold_Coexists()
    {
        // Arrange
        var first = AHold();
        var second = NewHold();

        // Act
        _room.Hold(second, _reservation, HotelId, Days(10, 15), Duration, Now).ShouldSucceed();

        // Assert
        _room.Claims.Select(claim => claim.HoldId).Should().BeEquivalentTo([first, second]);
    }

    [Fact]
    public void ReleaseHold_WithCoexistingOpenHold_LeavesOtherHoldConfirmable()
    {
        // Arrange
        var first = AHold();
        var second = AHold();

        // Act
        _room.ReleaseHold(first);

        // Assert
        _room.Claims.Should().ContainSingle().Which.HoldId.Should().Be(second);
        _room.IsFree(Days(10, 15), Now).Should().BeFalse();
        _room.ConfirmClaim(second, Now).ShouldSucceed();
        _room.IsFree(Days(10, 15), Now + Duration).Should().BeFalse();
    }

    [Fact]
    public void Hold_SameReservationAndIdenticalDaysWithFirmClaim_IsRefused()
    {
        // Arrange
        var first = AHold();
        _room.ConfirmClaim(first, Now).ShouldSucceed();

        // Act
        var refused = _room.Hold(NewHold(), _reservation, HotelId, Days(10, 15), Duration, Now).ShouldBeRefused();

        // Assert
        refused.Should().Be(Refusals.RoomNotAvailable);
        _room.Claims.Should().ContainSingle();
    }

    [Theory]
    [InlineData(9, 11)]
    [InlineData(14, 16)]
    [InlineData(11, 14)]
    [InlineData(9, 16)]
    public void Hold_SameReservationWithOverlappingDifferentDays_IsRefused(int from, int to)
    {
        // Arrange
        AHold();

        // Act
        var refused = _room.Hold(NewHold(), _reservation, HotelId, Days(from, to), Duration, Now).ShouldBeRefused();

        // Assert
        refused.Should().Be(Refusals.RoomNotAvailable);
        _room.Claims.Should().ContainSingle();
    }

    [Fact]
    public void PlanMaintenance_WithCoexistingOpenHolds_IsRefused()
    {
        // Arrange
        AHold();
        AHold();

        // Act
        var refused = _room.PlanMaintenance(NewMaintenance(), Days(10, 15), Now).ShouldBeRefused();

        // Assert
        refused.Should().Be(Refusals.RoomNotAvailable);
    }

    [Fact]
    public void Hold_OtherReservationWithCoexistingOpenHolds_IsRefused()
    {
        // Arrange
        AHold();
        AHold();

        // Act
        var refused = RefusedHold(10, 15);

        // Assert
        refused.Should().Be(Refusals.RoomNotAvailable);
    }

    [Fact]
    public void IsFree_AfterCoexistingOpenHoldsExpire_ReturnsTrue()
    {
        // Arrange
        AHold();
        AHold();

        // Act
        var free = _room.IsFree(Days(10, 15), Now + Duration);

        // Assert
        free.Should().BeTrue();
    }

    private HoldId AHold(int from = 10, int to = 15, ReservationId? reservation = null)
    {
        var holdId = NewHold();
        _room.Hold(holdId, reservation ?? _reservation, HotelId, Days(from, to), Duration, Now).ShouldSucceed();
        return holdId;
    }

    private Refusal RefusedHold(int from, int to, DateTimeOffset? now = null) =>
        _room.Hold(NewHold(), AReservation(), HotelId, Days(from, to), Duration, now ?? Now).ShouldBeRefused();

    private MaintenanceId AMaintenance(int from = 10, int to = 15)
    {
        var id = NewMaintenance();
        _room.PlanMaintenance(id, Days(from, to), Now).ShouldSucceed();
        return id;
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(2, 1)]
    public void PeriodCreate_EndNotAfterStart_IsRefused(int from, int to)
    {
        // Act & Assert
        Period.Create(new DateOnly(2027, 2, from), new DateOnly(2027, 2, to)).ShouldBeRefused().Code.Should().Be("period.invalid");
    }

    [Theory]
    [InlineData(9, 11)]
    [InlineData(14, 16)]
    [InlineData(11, 12)]
    [InlineData(9, 16)]
    [InlineData(10, 15)]
    public void Claim_OverlappingAHold_IsRefused(int from, int to)
    {
        // Arrange
        AHold();

        // Act
        RefusedHold(from, to).Code.Should().Be("room.not-available");
        _room.PlanMaintenance(NewMaintenance(), Days(from, to), Now).ShouldBeRefused().Should().Be(Refusals.RoomNotAvailable);

        // Assert
        _room.Claims.Should().ContainSingle();
        _room.Maintenances.Should().BeEmpty();
    }

    [Theory]
    [InlineData(5, 10)]
    [InlineData(15, 20)]
    public void Hold_PeriodOnlyTouchingAnother_IsAccepted(int from, int to)
    {
        // Arrange
        AHold();

        // Act
        AHold(from, to, AReservation());

        // Assert
        _room.Claims.Should().HaveCount(2);
    }

    [Fact]
    public void PlanMaintenance_RoomInMaintenance_BlocksHoldsAndMaintenance()
    {
        // Arrange
        AMaintenance();

        // Act & Assert
        RefusedHold(14, 16).Should().Be(Refusals.RoomNotAvailable);
        _room.PlanMaintenance(NewMaintenance(), Days(9, 11), Now).ShouldBeRefused().Should().Be(Refusals.RoomNotAvailable);
        AHold(15, 16);
    }

    [Fact]
    public void Hold_NewHoldOfTheSameReservation_DoesNotReplaceItsClaim()
    {
        // Arrange
        AHold();

        // Act
        _room.Hold(NewHold(), _reservation, HotelId, Days(12, 18), Duration, Now).ShouldBeRefused();

        // Assert
        _room.Claims.Should().ContainSingle();
    }

    [Fact]
    public void Hold_FreeRoom_EndsAfterTheDurationFromNow()
    {
        // Act
        AHold();

        // Assert
        var claim = _room.Claims.Should().ContainSingle().Subject;
        claim.HoldEndsAt.Should().Be(Now + Duration);
        claim.IsFirm.Should().BeFalse();
    }

    [Fact]
    public void Hold_AtAndBeforeItsEnd_CountsOnlyBeforeIt()
    {
        // Arrange
        AHold();

        // Act & Assert
        RefusedHold(10, 15, Now + Duration - TimeSpan.FromTicks(1));
        _room.IsFree(Days(10, 15), Now + Duration).Should().BeTrue();
        _room.Hold(NewHold(), AReservation(), HotelId, Days(10, 15), Duration, Now + Duration).ShouldSucceed();
    }

    [Fact]
    public void Hold_RepeatedBeforeItsEnd_ChangesNothing()
    {
        // Arrange
        var holdId = AHold();
        var version = _room.Version;

        // Act
        _room.Hold(holdId, _reservation, HotelId, Days(10, 15), Duration, Now.AddMinutes(1)).ShouldSucceed();

        // Assert
        _room.Claims.Should().ContainSingle().Which.HoldEndsAt.Should().Be(Now + Duration);
        _room.Version.Should().Be(version);
    }

    [Fact]
    public void Hold_RepeatedAfterItsEnd_HoldsAgain()
    {
        // Arrange
        var holdId = AHold();

        // Act
        _room.Hold(holdId, _reservation, HotelId, Days(10, 15), Duration, Now + Duration).ShouldSucceed();

        // Assert
        _room.Claims.Should().ContainSingle().Which.HoldEndsAt.Should().Be(Now + Duration + Duration);
    }

    [Fact]
    public void Hold_ForAnotherHotel_IsRefusedAsUnknownRoom()
    {
        // Act
        _room.Hold(NewHold(), _reservation, new HotelId(Guid.NewGuid()), Days(10, 15), Duration, Now)
            .ShouldBeRefused().Code.Should().Be("room.unknown");

        // Assert
        _room.Claims.Should().BeEmpty();
    }

    [Fact]
    public void ConfirmClaim_ConfirmedTwice_StaysFirm()
    {
        // Arrange
        var holdId = AHold();

        // Act
        _room.ConfirmClaim(holdId, Now).ShouldSucceed();
        var version = _room.Version;
        _room.ConfirmClaim(holdId, Now.AddDays(1)).ShouldSucceed();

        // Assert
        _room.Version.Should().Be(version);
        _room.Claims.Should().ContainSingle().Which.IsFirm.Should().BeTrue();
        RefusedHold(10, 15, Now.AddDays(1)).Should().Be(Refusals.RoomNotAvailable);
    }

    [Fact]
    public void ConfirmClaim_HoldThatEndsNow_IsRefused()
    {
        // Arrange
        var holdId = AHold();

        // Act & Assert
        _room.ConfirmClaim(holdId, Now + Duration).ShouldBeRefused().Code.Should().Be("hold.expired");
    }

    [Fact]
    public void ConfirmClaim_UnknownHold_IsRefused()
    {
        // Act & Assert
        _room.ConfirmClaim(NewHold(), Now).ShouldBeRefused().Should().Be(Refusals.HoldExpired);
    }

    [Fact]
    public void ReleaseHold_Repeated_RemovesTheHoldOnce()
    {
        // Arrange
        var holdId = AHold();

        // Act
        _room.ReleaseHold(holdId);
        var version = _room.Version;
        _room.ReleaseHold(holdId);

        // Assert
        _room.Claims.Should().BeEmpty();
        _room.Version.Should().Be(version);
    }

    [Fact]
    public void ReleaseHold_FirmClaim_LeavesIt()
    {
        // Arrange
        var holdId = AHold();
        _room.ConfirmClaim(holdId, Now).ShouldSucceed();

        // Act
        _room.ReleaseHold(holdId);

        // Assert
        _room.Claims.Should().ContainSingle();
    }

    [Fact]
    public void GiveUp_OneClaimOfSeveral_RemovesOnlyThatClaim()
    {
        // Arrange
        var old = AHold(10, 15);
        _room.ConfirmClaim(old, Now).ShouldSucceed();
        var proposed = AHold(20, 25);

        // Act & Assert
        _room.GiveUp(AReservation(), old);
        _room.Claims.Should().HaveCount(2);
        _room.GiveUp(_reservation, old);
        _room.GiveUp(_reservation, old);

        _room.Claims.Should().ContainSingle().Which.HoldId.Should().Be(proposed);
    }

    [Fact]
    public void CancelReservation_WithSeveralClaims_RemovesOnlyItsOwn()
    {
        // Arrange
        var firm = AHold(10, 15);
        _room.ConfirmClaim(firm, Now).ShouldSucceed();
        AHold(20, 25);
        var other = AHold(15, 20, AReservation());

        // Act
        _room.CancelReservation(_reservation);
        _room.CancelReservation(_reservation);

        // Assert
        _room.Claims.Should().ContainSingle().Which.HoldId.Should().Be(other);
    }

    [Fact]
    public void Deactivate_RoomWithClaims_KeepsThemAndTakesNoNewOnes()
    {
        // Arrange
        var holdId = AHold();
        var maintenance = AMaintenance(20, 25);

        // Act
        _room.Deactivate();

        // Assert
        RefusedHold(1, 5).Should().Be(Refusals.RoomNotAvailable);
        _room.PlanMaintenance(NewMaintenance(), Days(1, 5), Now).ShouldBeRefused();
        _room.IsFree(Days(1, 5), Now).Should().BeFalse();
        _room.Claims.Should().ContainSingle();
        _room.Hold(holdId, _reservation, HotelId, Days(10, 15), Duration, Now).ShouldSucceed();
        _room.ConfirmClaim(holdId, Now).ShouldSucceed();
        _room.ChangeMaintenance(maintenance, Days(20, 26), Now).ShouldSucceed();
        _room.CompleteMaintenance(maintenance).ShouldSucceed();
    }

    [Fact]
    public void Deactivate_Repeated_ChangesNothing()
    {
        // Arrange
        _room.Deactivate();
        var version = _room.Version;

        // Act
        _room.Deactivate();

        // Assert
        _room.IsActive.Should().BeFalse();
        _room.Version.Should().Be(version);
    }

    [Fact]
    public void Version_EveryChangeOfClaims_IsRaised()
    {
        // Arrange
        var versions = new List<int> { _room.Version };
        void Record() => versions.Add(_room.Version);

        // Act
        var holdId = AHold();
        Record();
        _room.ConfirmClaim(holdId, Now);
        Record();
        _room.GiveUp(_reservation, holdId);
        Record();
        var released = AHold();
        Record();
        _room.ReleaseHold(released);
        Record();
        AHold();
        Record();
        _room.CancelReservation(_reservation);
        Record();
        var maintenance = AMaintenance();
        Record();
        _room.ChangeMaintenance(maintenance, Days(1, 2), Now);
        Record();
        _room.CompleteMaintenance(maintenance);
        Record();
        _room.CancelMaintenance(AMaintenance());
        Record();
        _room.Deactivate();
        Record();

        // Assert
        versions.Should().BeInAscendingOrder().And.OnlyHaveUniqueItems();
    }

    [Fact]
    public void Version_RefusedOperation_IsNotRaised()
    {
        // Arrange
        var holdId = AHold();
        var planned = AMaintenance(20, 25);
        var cancelled = AMaintenance(1, 5);
        _room.CancelMaintenance(cancelled).ShouldSucceed();
        var version = _room.Version;

        // Act
        RefusedHold(10, 15);
        _room.Hold(NewHold(), _reservation, new HotelId(Guid.NewGuid()), Days(1, 5), Duration, Now).ShouldBeRefused();
        _room.ConfirmClaim(holdId, Now + Duration).ShouldBeRefused();
        _room.ConfirmClaim(NewHold(), Now).ShouldBeRefused();
        _room.PlanMaintenance(NewMaintenance(), Days(10, 15), Now).ShouldBeRefused();
        _room.ChangeMaintenance(planned, Days(10, 15), Now).ShouldBeRefused();
        _room.ChangeMaintenance(cancelled, Days(1, 5), Now).ShouldBeRefused();
        _room.CompleteMaintenance(cancelled).ShouldBeRefused();
        _room.CancelMaintenance(NewMaintenance()).ShouldBeRefused();

        // Assert
        _room.Version.Should().Be(version);
    }

    [Fact]
    public void ChangeMaintenance_OntoItsOwnDays_IsAccepted()
    {
        // Arrange
        var id = AMaintenance();

        // Act
        _room.ChangeMaintenance(id, Days(12, 18), Now).ShouldSucceed();

        // Assert
        _room.Maintenances.Should().ContainSingle().Which.Period.Should().Be(Days(12, 18));
        AHold(10, 12);
    }

    [Fact]
    public void ChangeMaintenance_OntoAClaim_IsRefused()
    {
        // Arrange
        var id = AMaintenance();
        AHold(20, 25);
        AMaintenance(1, 5);

        // Act & Assert
        _room.ChangeMaintenance(id, Days(10, 21), Now).ShouldBeRefused().Should().Be(Refusals.RoomNotAvailable);
        _room.ChangeMaintenance(id, Days(4, 15), Now).ShouldBeRefused();

        _room.Maintenances[0].Period.Should().Be(Days(10, 15));
    }

    [Fact]
    public void CompleteMaintenance_BeforeItsEnd_FreesTheRoom()
    {
        // Arrange
        var id = AMaintenance();

        // Act
        _room.CompleteMaintenance(id).ShouldSucceed();

        // Assert
        _room.Maintenances.Should().ContainSingle().Which.Status.Should().Be(MaintenanceStatus.Completed);
        AHold();
    }

    [Fact]
    public void CancelMaintenance_PlannedMaintenance_FreesTheRoom()
    {
        // Arrange
        var id = AMaintenance();

        // Act
        _room.CancelMaintenance(id).ShouldSucceed();

        // Assert
        _room.Maintenances.Should().ContainSingle().Which.Status.Should().Be(MaintenanceStatus.Cancelled);
        AHold();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ChangeMaintenance_NotPlannedAnyMore_IsRefused(bool completed)
    {
        // Arrange
        var id = AMaintenance();
        (completed ? _room.CompleteMaintenance(id) : _room.CancelMaintenance(id)).ShouldSucceed();

        // Act & Assert
        _room.ChangeMaintenance(id, Days(1, 2), Now).ShouldBeRefused().Code.Should().Be("maintenance.not-planned");
        _room.CompleteMaintenance(id).ShouldBeRefused().Should().Be(Refusals.MaintenanceNotPlanned);
        _room.CancelMaintenance(id).ShouldBeRefused().Should().Be(Refusals.MaintenanceNotPlanned);
    }

    [Fact]
    public void Maintenance_UnknownId_IsRefused()
    {
        // Arrange
        var id = NewMaintenance();

        // Act & Assert
        _room.ChangeMaintenance(id, Days(1, 2), Now).ShouldBeRefused().Code.Should().Be("maintenance.unknown");
        _room.CompleteMaintenance(id).ShouldBeRefused().Should().Be(Refusals.MaintenanceUnknown);
        _room.CancelMaintenance(id).ShouldBeRefused().Should().Be(Refusals.MaintenanceUnknown);
    }

    [Fact]
    public void PlanMaintenance_MissingOrUsedId_IsRefused()
    {
        // Arrange
        var id = AMaintenance();
        _room.CancelMaintenance(id).ShouldSucceed();

        // Act & Assert
        _room.PlanMaintenance(id, Days(1, 5), Now).ShouldBeRefused().Code.Should().Be("maintenance.already-planned");
        _room.PlanMaintenance(new MaintenanceId(Guid.Empty), Days(1, 5), Now).ShouldBeRefused().Code.Should().Be("maintenance.missing-id");
        _room.Maintenances.Should().ContainSingle();
    }

    [Fact]
    public void PlanMaintenance_OverAnEndedHold_IsAccepted()
    {
        // Arrange
        AHold();

        // Act & Assert
        _room.PlanMaintenance(NewMaintenance(), Days(10, 15), Now + Duration).ShouldSucceed();
    }

    [Fact]
    public void PlanMaintenance_OfAFreePeriod_RaisesMaintenancePlanned()
    {
        // Arrange
        var id = NewMaintenance();

        // Act
        var result = _room.PlanMaintenance(id, Days(10, 15), Now);

        // Assert
        result.ShouldSucceed();
        _room.DomainEvents.Should().Equal(new MaintenancePlanned(_room.Id, id));
    }

    [Fact]
    public void ChangeMaintenance_ThenCompleted_RaisesBothChangesInOrder()
    {
        // Arrange
        var id = AMaintenance();

        // Act
        _room.ChangeMaintenance(id, Days(12, 18), Now).ShouldSucceed();
        _room.CompleteMaintenance(id).ShouldSucceed();

        // Assert
        _room.DomainEvents.Should().Equal(
            new MaintenancePlanned(_room.Id, id), new MaintenanceChanged(_room.Id, id), new MaintenanceCompleted(_room.Id, id));
    }

    [Fact]
    public void CancelMaintenance_OfPlannedMaintenance_RaisesMaintenanceCancelled()
    {
        // Arrange
        var id = AMaintenance();

        // Act
        _room.CancelMaintenance(id).ShouldSucceed();

        // Assert
        _room.DomainEvents.Should().Equal(new MaintenancePlanned(_room.Id, id), new MaintenanceCancelled(_room.Id, id));
    }

    [Fact]
    public void RoomOperations_RefusedOrAboutClaims_RaiseNoDomainEvent()
    {
        // Arrange
        var holdId = AHold();

        // Act
        _room.ConfirmClaim(holdId, Now).ShouldSucceed();
        _room.PlanMaintenance(NewMaintenance(), Days(10, 15), Now).ShouldBeRefused();
        _room.CompleteMaintenance(NewMaintenance()).ShouldBeRefused();
        _room.GiveUp(_reservation, holdId);
        _room.Deactivate();

        // Assert
        _room.DomainEvents.Should().BeEmpty();
    }

    [Fact]
    public void ToString_OfATypedId_IsThePlainGuid()
    {
        // Arrange
        var value = Guid.NewGuid();

        // Act
        var texts = new[]
        {
            $"{new RoomId(value)}", $"{new HotelId(value)}", $"{new HoldId(value)}", $"{new ReservationId(value)}",
            "" + new MaintenanceId(value)
        };

        // Assert
        texts.Should().AllBe(value.ToString());
    }
}
