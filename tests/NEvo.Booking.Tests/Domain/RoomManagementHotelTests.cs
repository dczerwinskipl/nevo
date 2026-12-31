using FluentAssertions;
using NEvo.Booking.RoomManagement.Domain;

namespace NEvo.Booking.Tests.Domain;

public class RoomManagementHotelTests
{
    private static readonly Guid Id = Guid.NewGuid();

    [Fact]
    public void Add_NameWithSpaces_KeepsThem()
    {
        // Act & Assert
        Hotel.Add(Id, " Hotel A ").ShouldSucceed().Should().BeEquivalentTo(new { Id, Name = " Hotel A " });
    }

    [Fact]
    public void Add_WithoutAnId_IsRefused()
    {
        // Act & Assert
        Hotel.Add(Guid.Empty, "Hotel A").ShouldBeRefused().Should().Be(Refusals.HotelMissingId);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void AddOrRename_WithoutAName_IsRefused(string? name)
    {
        // Arrange
        var hotel = Hotel.Add(Id, "Hotel A").ShouldSucceed();
        var version = hotel.Version;

        // Act & Assert
        Hotel.Add(Id, name!).ShouldBeRefused().Should().Be(Refusals.HotelInvalidName);
        hotel.Rename(name!).ShouldBeRefused().Should().Be(Refusals.HotelInvalidName);
        hotel.Name.Should().Be("Hotel A");
        hotel.Version.Should().Be(version);
    }

    [Fact]
    public void AddOrRename_NameLongerThanTheLimit_IsRefused()
    {
        // Arrange
        var longest = new string('a', Hotel.MaxNameLength);
        var hotel = Hotel.Add(Id, longest).ShouldSucceed();

        // Act & Assert
        Hotel.Add(Id, longest + "a").ShouldBeRefused().Should().Be(Refusals.HotelNameTooLong);
        hotel.Rename(longest + "a").ShouldBeRefused().Should().Be(Refusals.HotelNameTooLong);
        hotel.Name.Should().Be(longest);
    }

    [Fact]
    public void Rename_OnlyARealChange_ReplacesTheVersion()
    {
        // Arrange
        var hotel = Hotel.Add(Id, "Hotel A").ShouldSucceed();
        var version = hotel.Version;
        version.Should().NotBe(Guid.Empty);

        // Act & Assert
        hotel.Rename("Hotel A").ShouldSucceed();
        hotel.Version.Should().Be(version);
        hotel.Rename("Hotel Baltic").ShouldSucceed();

        hotel.Name.Should().Be("Hotel Baltic");
        hotel.Version.Should().NotBe(version).And.NotBe(Guid.Empty);
    }
}
