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
    public void Period_EndsAfterItStarts(int from, int to) =>
        Period.Create(new DateOnly(2027, 2, from), new DateOnly(2027, 2, to)).ShouldBeRefused().Code.Should().Be("period.invalid");

    [Theory]
    [InlineData(9, 11)]
    [InlineData(14, 16)]
    [InlineData(11, 12)]
    [InlineData(9, 16)]
    [InlineData(10, 15)]
    public void OverlappingClaims_AreRefused(int from, int to)
    {
        AHold();

        RefusedHold(from, to).Code.Should().Be("room.not-available");
        _room.PlanMaintenance(NewMaintenance(), Days(from, to), Now).ShouldBeRefused().Should().Be(Refusals.RoomNotAvailable);
        _room.Claims.Should().ContainSingle();
        _room.Maintenances.Should().BeEmpty();
    }

    [Theory]
    [InlineData(5, 10)]
    [InlineData(15, 20)]
    public void TouchingPeriods_DoNotOverlap(int from, int to)
    {
        AHold();

        AHold(from, to, AReservation());

        _room.Claims.Should().HaveCount(2);
    }

    [Fact]
    public void Maintenance_BlocksHoldsAndOtherMaintenance()
    {
        AMaintenance();

        RefusedHold(14, 16).Should().Be(Refusals.RoomNotAvailable);
        _room.PlanMaintenance(NewMaintenance(), Days(9, 11), Now).ShouldBeRefused().Should().Be(Refusals.RoomNotAvailable);
        AHold(15, 16);
    }

    [Fact]
    public void NewHoldOfTheSameReservation_DoesNotReplaceItsClaim()
    {
        AHold();

        _room.Hold(NewHold(), _reservation, HotelId, Days(12, 18), Duration, Now).ShouldBeRefused();

        _room.Claims.Should().ContainSingle();
    }

    [Fact]
    public void Hold_HasAnEnd_SetFromTheCurrentTime()
    {
        AHold();

        var claim = _room.Claims.Should().ContainSingle().Subject;
        claim.HoldEndsAt.Should().Be(Now + Duration);
        claim.IsFirm.Should().BeFalse();
    }

    [Fact]
    public void Hold_CountsUntilItsEnd_AndNotAtIt()
    {
        AHold();

        RefusedHold(10, 15, Now + Duration - TimeSpan.FromTicks(1));
        _room.IsFree(Days(10, 15), Now + Duration).Should().BeTrue();
        _room.Hold(NewHold(), AReservation(), HotelId, Days(10, 15), Duration, Now + Duration).ShouldSucceed();
    }

    [Fact]
    public void RepeatedHold_SucceedsAndChangesNothing()
    {
        var holdId = AHold();
        var version = _room.Version;

        _room.Hold(holdId, _reservation, HotelId, Days(10, 15), Duration, Now.AddMinutes(1)).ShouldSucceed();

        _room.Claims.Should().ContainSingle().Which.HoldEndsAt.Should().Be(Now + Duration);
        _room.Version.Should().Be(version);
    }

    [Fact]
    public void RepeatedHold_AfterItsEnd_HoldsAgain()
    {
        var holdId = AHold();

        _room.Hold(holdId, _reservation, HotelId, Days(10, 15), Duration, Now + Duration).ShouldSucceed();

        _room.Claims.Should().ContainSingle().Which.HoldEndsAt.Should().Be(Now + Duration + Duration);
    }

    [Fact]
    public void Hold_ForAnotherHotel_IsRefusedAsUnknownRoom()
    {
        _room.Hold(NewHold(), _reservation, new HotelId(Guid.NewGuid()), Days(10, 15), Duration, Now)
            .ShouldBeRefused().Code.Should().Be("room.unknown");

        _room.Claims.Should().BeEmpty();
    }

    [Fact]
    public void ConfirmedClaim_IsFirm_AndCanBeConfirmedAgain()
    {
        var holdId = AHold();

        _room.ConfirmClaim(holdId, Now).ShouldSucceed();
        var version = _room.Version;
        _room.ConfirmClaim(holdId, Now.AddDays(1)).ShouldSucceed();

        _room.Version.Should().Be(version);
        _room.Claims.Should().ContainSingle().Which.IsFirm.Should().BeTrue();
        RefusedHold(10, 15, Now.AddDays(1)).Should().Be(Refusals.RoomNotAvailable);
    }

    [Fact]
    public void Confirm_OfAHoldThatEndsNow_IsRefused()
    {
        var holdId = AHold();

        _room.ConfirmClaim(holdId, Now + Duration).ShouldBeRefused().Code.Should().Be("hold.expired");
    }

    [Fact]
    public void Confirm_OfAnUnknownHold_IsRefused() =>
        _room.ConfirmClaim(NewHold(), Now).ShouldBeRefused().Should().Be(Refusals.HoldExpired);

    [Fact]
    public void Release_RemovesAHold_AndCanBeRepeated()
    {
        var holdId = AHold();

        _room.ReleaseHold(holdId);
        var version = _room.Version;
        _room.ReleaseHold(holdId);

        _room.Claims.Should().BeEmpty();
        _room.Version.Should().Be(version);
    }

    [Fact]
    public void Release_LeavesAFirmClaim()
    {
        var holdId = AHold();
        _room.ConfirmClaim(holdId, Now).ShouldSucceed();

        _room.ReleaseHold(holdId);

        _room.Claims.Should().ContainSingle();
    }

    [Fact]
    public void GivingUp_RemovesThatOneClaim_AlsoAFirmOne()
    {
        var old = AHold(10, 15);
        _room.ConfirmClaim(old, Now).ShouldSucceed();
        var proposed = AHold(20, 25);

        _room.GiveUp(AReservation(), old);
        _room.Claims.Should().HaveCount(2);
        _room.GiveUp(_reservation, old);
        _room.GiveUp(_reservation, old);

        _room.Claims.Should().ContainSingle().Which.HoldId.Should().Be(proposed);
    }

    [Fact]
    public void CancelledReservation_LosesAllItsClaims_AndOnlyThose()
    {
        var firm = AHold(10, 15);
        _room.ConfirmClaim(firm, Now).ShouldSucceed();
        AHold(20, 25);
        var other = AHold(15, 20, AReservation());

        _room.CancelReservation(_reservation);
        _room.CancelReservation(_reservation);

        _room.Claims.Should().ContainSingle().Which.HoldId.Should().Be(other);
    }

    [Fact]
    public void DeactivatedRoom_TakesNoNewClaims_AndKeepsTheExistingOnes()
    {
        var holdId = AHold();
        var maintenance = AMaintenance(20, 25);

        _room.Deactivate();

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
    public void Deactivation_CanBeRepeated()
    {
        _room.Deactivate();
        var version = _room.Version;

        _room.Deactivate();

        _room.IsActive.Should().BeFalse();
        _room.Version.Should().Be(version);
    }

    [Fact]
    public void EveryChangeOfClaims_RaisesTheVersion()
    {
        var versions = new List<int> { _room.Version };
        void Record() => versions.Add(_room.Version);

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

        versions.Should().BeInAscendingOrder().And.OnlyHaveUniqueItems();
    }

    [Fact]
    public void RefusedOperation_DoesNotRaiseTheVersion()
    {
        var holdId = AHold();
        var planned = AMaintenance(20, 25);
        var cancelled = AMaintenance(1, 5);
        _room.CancelMaintenance(cancelled).ShouldSucceed();
        var version = _room.Version;

        RefusedHold(10, 15);
        _room.Hold(NewHold(), _reservation, new HotelId(Guid.NewGuid()), Days(1, 5), Duration, Now).ShouldBeRefused();
        _room.ConfirmClaim(holdId, Now + Duration).ShouldBeRefused();
        _room.ConfirmClaim(NewHold(), Now).ShouldBeRefused();
        _room.PlanMaintenance(NewMaintenance(), Days(10, 15), Now).ShouldBeRefused();
        _room.ChangeMaintenance(planned, Days(10, 15), Now).ShouldBeRefused();
        _room.ChangeMaintenance(cancelled, Days(1, 5), Now).ShouldBeRefused();
        _room.CompleteMaintenance(cancelled).ShouldBeRefused();
        _room.CancelMaintenance(NewMaintenance()).ShouldBeRefused();

        _room.Version.Should().Be(version);
    }

    [Fact]
    public void PlannedMaintenance_CanBeChanged_AlsoOntoDaysItAlreadyHas()
    {
        var id = AMaintenance();

        _room.ChangeMaintenance(id, Days(12, 18), Now).ShouldSucceed();

        _room.Maintenances.Should().ContainSingle().Which.Period.Should().Be(Days(12, 18));
        AHold(10, 12);
    }

    [Fact]
    public void ChangeOfMaintenance_OntoAClaim_IsRefused()
    {
        var id = AMaintenance();
        AHold(20, 25);
        AMaintenance(1, 5);

        _room.ChangeMaintenance(id, Days(10, 21), Now).ShouldBeRefused().Should().Be(Refusals.RoomNotAvailable);
        _room.ChangeMaintenance(id, Days(4, 15), Now).ShouldBeRefused();

        _room.Maintenances[0].Period.Should().Be(Days(10, 15));
    }

    [Fact]
    public void CompletedMaintenance_FreesTheRoom_AlsoBeforeItsEnd()
    {
        var id = AMaintenance();

        _room.CompleteMaintenance(id).ShouldSucceed();

        _room.Maintenances.Should().ContainSingle().Which.Status.Should().Be(MaintenanceStatus.Completed);
        AHold();
    }

    [Fact]
    public void CancelledMaintenance_FreesTheRoom()
    {
        var id = AMaintenance();

        _room.CancelMaintenance(id).ShouldSucceed();

        _room.Maintenances.Should().ContainSingle().Which.Status.Should().Be(MaintenanceStatus.Cancelled);
        AHold();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OnlyPlannedMaintenance_CanBeChanged(bool completed)
    {
        var id = AMaintenance();
        (completed ? _room.CompleteMaintenance(id) : _room.CancelMaintenance(id)).ShouldSucceed();

        _room.ChangeMaintenance(id, Days(1, 2), Now).ShouldBeRefused().Code.Should().Be("maintenance.not-planned");
        _room.CompleteMaintenance(id).ShouldBeRefused().Should().Be(Refusals.MaintenanceNotPlanned);
        _room.CancelMaintenance(id).ShouldBeRefused().Should().Be(Refusals.MaintenanceNotPlanned);
    }

    [Fact]
    public void UnknownMaintenance_IsRefused()
    {
        var id = NewMaintenance();

        _room.ChangeMaintenance(id, Days(1, 2), Now).ShouldBeRefused().Code.Should().Be("maintenance.unknown");
        _room.CompleteMaintenance(id).ShouldBeRefused().Should().Be(Refusals.MaintenanceUnknown);
        _room.CancelMaintenance(id).ShouldBeRefused().Should().Be(Refusals.MaintenanceUnknown);
    }

    [Fact]
    public void MaintenanceId_IsNeeded_AndUsedOnce_AlsoAfterACancellation()
    {
        var id = AMaintenance();
        _room.CancelMaintenance(id).ShouldSucceed();

        _room.PlanMaintenance(id, Days(1, 5), Now).ShouldBeRefused().Code.Should().Be("maintenance.already-planned");
        _room.PlanMaintenance(new MaintenanceId(Guid.Empty), Days(1, 5), Now).ShouldBeRefused().Code.Should().Be("maintenance.missing-id");
        _room.Maintenances.Should().ContainSingle();
    }

    [Fact]
    public void EndedHold_DoesNotBlockMaintenance()
    {
        AHold();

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
    public void ChangeMaintenance_ThenCompleteIt_RaisesBothChangesInOrder()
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
    public void RoomOperations_WhenRefusedOrAboutClaims_RaiseNoDomainEvent()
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
