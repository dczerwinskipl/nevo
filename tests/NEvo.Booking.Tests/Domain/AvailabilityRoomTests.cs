using FluentAssertions;
using NEvo.Booking.Availability.Domain;

namespace NEvo.Booking.Tests.Domain;

public class AvailabilityRoomTests
{
    private static readonly DateTimeOffset Now = new(2027, 1, 10, 12, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan Duration = TimeSpan.FromMinutes(15);
    private static readonly Guid HotelId = Guid.NewGuid();

    private readonly Room _room = Room.Register(Guid.NewGuid(), HotelId);
    private readonly Guid _reservation = Guid.NewGuid();

    private static Period Days(int from, int to) =>
        Period.Create(new DateOnly(2027, 2, from), new DateOnly(2027, 2, to)).ShouldSucceed();

    private Guid AHold(int from = 10, int to = 15, Guid? reservation = null)
    {
        var holdId = Guid.NewGuid();
        _room.Hold(holdId, reservation ?? _reservation, HotelId, Days(from, to), Duration, Now).ShouldSucceed();
        return holdId;
    }

    private Refusal RefusedHold(int from, int to, DateTimeOffset? now = null) =>
        _room.Hold(Guid.NewGuid(), Guid.NewGuid(), HotelId, Days(from, to), Duration, now ?? Now).ShouldBeRefused();

    private Guid AMaintenance(int from = 10, int to = 15)
    {
        var id = Guid.NewGuid();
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
        _room.PlanMaintenance(Guid.NewGuid(), Days(from, to), Now).ShouldBeRefused().Should().Be(Refusals.RoomNotAvailable);
        _room.Claims.Should().ContainSingle();
        _room.Maintenances.Should().BeEmpty();
    }

    [Theory]
    [InlineData(5, 10)]
    [InlineData(15, 20)]
    public void TouchingPeriods_DoNotOverlap(int from, int to)
    {
        AHold();

        AHold(from, to, Guid.NewGuid());

        _room.Claims.Should().HaveCount(2);
    }

    [Fact]
    public void Maintenance_BlocksHoldsAndOtherMaintenance()
    {
        AMaintenance();

        RefusedHold(14, 16).Should().Be(Refusals.RoomNotAvailable);
        _room.PlanMaintenance(Guid.NewGuid(), Days(9, 11), Now).ShouldBeRefused().Should().Be(Refusals.RoomNotAvailable);
        AHold(15, 16);
    }

    [Fact]
    public void NewHoldOfTheSameReservation_DoesNotReplaceItsClaim()
    {
        AHold();

        _room.Hold(Guid.NewGuid(), _reservation, HotelId, Days(12, 18), Duration, Now).ShouldBeRefused();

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
        _room.Hold(Guid.NewGuid(), Guid.NewGuid(), HotelId, Days(10, 15), Duration, Now + Duration).ShouldSucceed();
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
        _room.Hold(Guid.NewGuid(), _reservation, Guid.NewGuid(), Days(10, 15), Duration, Now)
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
        _room.ConfirmClaim(Guid.NewGuid(), Now).ShouldBeRefused().Should().Be(Refusals.HoldExpired);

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

        _room.GiveUp(Guid.NewGuid(), old);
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
        var other = AHold(15, 20, Guid.NewGuid());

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
        _room.PlanMaintenance(Guid.NewGuid(), Days(1, 5), Now).ShouldBeRefused();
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
        _room.Hold(Guid.NewGuid(), _reservation, Guid.NewGuid(), Days(1, 5), Duration, Now).ShouldBeRefused();
        _room.ConfirmClaim(holdId, Now + Duration).ShouldBeRefused();
        _room.ConfirmClaim(Guid.NewGuid(), Now).ShouldBeRefused();
        _room.PlanMaintenance(Guid.NewGuid(), Days(10, 15), Now).ShouldBeRefused();
        _room.ChangeMaintenance(planned, Days(10, 15), Now).ShouldBeRefused();
        _room.ChangeMaintenance(cancelled, Days(1, 5), Now).ShouldBeRefused();
        _room.CompleteMaintenance(cancelled).ShouldBeRefused();
        _room.CancelMaintenance(Guid.NewGuid()).ShouldBeRefused();

        _room.Version.Should().Be(version);
    }

    [Fact]
    public void VersionConflict_HasAStableCode() =>
        Refusals.RoomChangedMeanwhile.Code.Should().Be("room.changed-meanwhile");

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
        var id = Guid.NewGuid();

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
        _room.PlanMaintenance(Guid.Empty, Days(1, 5), Now).ShouldBeRefused().Code.Should().Be("maintenance.missing-id");
        _room.Maintenances.Should().ContainSingle();
    }

    [Fact]
    public void EndedHold_DoesNotBlockMaintenance()
    {
        AHold();

        _room.PlanMaintenance(Guid.NewGuid(), Days(10, 15), Now + Duration).ShouldSucceed();
    }
}
