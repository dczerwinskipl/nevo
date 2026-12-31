using FluentAssertions;
using NEvo.Booking.RoomManagement.Domain;

namespace NEvo.Booking.Tests.Domain;

public class RoomManagementRoomTests
{
    private static readonly Guid Id = Guid.NewGuid();
    private static readonly Guid HotelId = Guid.NewGuid();

    private static Room ARoom() => Room.Register(Id, HotelId, "101", 2).ShouldSucceed();

    [Fact]
    public void Register_ValidData_GivesAnActiveRoom()
    {
        // Act
        var room = ARoom();

        // Assert
        room.Should().BeEquivalentTo(new { Id, HotelId, Name = "101", Capacity = 2, Status = RoomStatus.Active });
    }

    [Theory]
    [InlineData("", 2, "room.invalid-name")]
    [InlineData("  ", 2, "room.invalid-name")]
    [InlineData("101", 0, "room.invalid-capacity")]
    public void Register_WithoutNameOrCapacity_IsRefused(string name, int capacity, string code)
    {
        // Act & Assert
        Room.Register(Id, HotelId, name, capacity).ShouldBeRefused().Code.Should().Be(code);
    }

    [Fact]
    public void Register_WithoutAnId_IsRefused()
    {
        // Act & Assert
        Room.Register(Guid.Empty, HotelId, "101", 2).ShouldBeRefused().Code.Should().Be("room.missing-id");
    }

    [Fact]
    public void RegisterOrChange_NameLongerThanTheLimit_IsRefused()
    {
        // Arrange
        var longest = new string('a', Room.MaxNameLength);
        var room = Room.Register(Id, HotelId, longest, 2).ShouldSucceed();

        // Act & Assert
        Room.Register(Id, HotelId, longest + "a", 2).ShouldBeRefused().Code.Should().Be("room.name-too-long");
        room.Change(longest + "a", 2).ShouldBeRefused().Should().Be(Refusals.NameTooLong);
    }

    [Fact]
    public void Change_ActiveRoom_TakesTheNewData()
    {
        // Arrange
        var room = ARoom();

        // Act
        room.Change("Suite", 1).ShouldSucceed();

        // Assert
        room.Name.Should().Be("Suite");
        room.Capacity.Should().Be(1);
    }

    [Fact]
    public void Change_RefusedCapacity_LeavesTheRoomAsItWas()
    {
        // Arrange
        var room = ARoom();

        // Act
        room.Change("Suite", 0).ShouldBeRefused().Should().Be(Refusals.InvalidCapacity);

        // Assert
        room.Name.Should().Be("101");
        room.Capacity.Should().Be(2);
    }

    [Fact]
    public void Change_InactiveRoom_IsRefused()
    {
        // Arrange
        var room = ARoom();
        room.Deactivate().ShouldSucceed();

        // Act
        room.Change("Suite", 3).ShouldBeRefused().Code.Should().Be("room.inactive");

        // Assert
        room.Name.Should().Be("101");
        room.Capacity.Should().Be(2);
    }

    [Fact]
    public void Version_EveryChange_IsReplaced()
    {
        // Arrange
        var room = ARoom();
        var version = room.Version;
        version.Should().NotBe(Guid.Empty);

        // Act & Assert
        room.Change("Suite", 2).ShouldSucceed();
        room.Version.Should().NotBe(version).And.NotBe(Guid.Empty);
        version = room.Version;
        room.Change("Suite", 3).ShouldSucceed();
        room.Version.Should().NotBe(version).And.NotBe(Guid.Empty);
        version = room.Version;
        room.Deactivate().ShouldSucceed();
        room.Version.Should().NotBe(version).And.NotBe(Guid.Empty);
    }

    [Fact]
    public void Version_RefusedOrEmptyChange_IsNotRaised()
    {
        // Arrange
        var room = ARoom();
        var version = room.Version;

        // Act & Assert
        room.Change("101", 2).ShouldSucceed();
        room.Change("", 2).ShouldBeRefused();
        room.Change("101", 0).ShouldBeRefused();
        room.Version.Should().Be(version);

        room.Deactivate().ShouldSucceed();
        version = room.Version;
        room.Change("Suite", 3).ShouldBeRefused();
        room.Deactivate().ShouldBeRefused();

        room.Version.Should().Be(version);
    }

    [Fact]
    public void Deactivate_Twice_IsRefused()
    {
        // Arrange
        var room = ARoom();
        room.Deactivate().ShouldSucceed();

        // Act
        room.Deactivate().ShouldBeRefused().Should().Be(Refusals.RoomInactive);

        // Assert
        room.Status.Should().Be(RoomStatus.Inactive);
    }
}
