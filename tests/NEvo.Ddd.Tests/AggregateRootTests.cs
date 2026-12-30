using System.ComponentModel.DataAnnotations.Schema;

namespace NEvo.Ddd.Tests;

public class AggregateRootTests
{
    [Fact]
    public void Constructor_WithId_SetsIdAndHasNoEvents()
    {
        // Arrange
        var id = Guid.NewGuid();

        // Act
        var room = new Room(id);

        // Assert
        room.Id.Should().Be(id);
        room.DomainEvents.Should().BeEmpty();
    }

    [Fact]
    public void Constructor_Parameterless_LeavesDefaultIdAndHasNoEvents()
    {
        // Arrange
        // Nothing to arrange: this is the constructor persistence uses.

        // Act
        var room = new Room();

        // Assert
        room.Id.Should().Be(Guid.Empty);
        room.DomainEvents.Should().BeEmpty();
    }

    [Fact]
    public void Raise_SeveralEvents_KeepsRaiseOrder()
    {
        // Arrange
        var room = new Room(Guid.NewGuid());

        // Act
        room.Record(new Renamed("b"));
        room.Record(new Renamed("a"));
        room.Record(new Renamed("c"));

        // Assert
        room.DomainEvents.Should().Equal(new Renamed("b"), new Renamed("a"), new Renamed("c"));
    }

    [Fact]
    public void Raise_NullEvent_ThrowsArgumentNullException()
    {
        // Arrange
        var room = new Room(Guid.NewGuid());

        // Act
        var act = () => room.Record(null!);

        // Assert
        act.Should().Throw<ArgumentNullException>();
        room.DomainEvents.Should().BeEmpty();
    }

    [Fact]
    public void DomainEvents_CastToMutableList_CannotBeChanged()
    {
        // Arrange
        var room = new Room(Guid.NewGuid());
        room.Record(new Renamed("a"));
        var view = (IList<IDomainEvent>)room.DomainEvents;

        // Act
        var act = () => view.Add(new Renamed("b"));

        // Assert
        act.Should().Throw<NotSupportedException>();
        room.DomainEvents.Should().ContainSingle();
    }

    [Fact]
    public void DomainEvents_Declaration_IsNotMapped()
    {
        // Arrange
        var property = typeof(AggregateRoot<Guid>).GetProperty(nameof(AggregateRoot<Guid>.DomainEvents))!;

        // Act
        var attributes = property.GetCustomAttributes(typeof(NotMappedAttribute), inherit: true);

        // Assert
        attributes.Should().ContainSingle();
    }

    [Fact]
    public void TakeDomainEvents_WaitingEvents_ReturnsThemInOrderAndForgetsThem()
    {
        // Arrange
        var room = new Room(Guid.NewGuid());
        room.Record(new Renamed("a"));
        room.Record(new Renamed("b"));
        IDomainEventSource source = room;

        // Act
        var first = source.TakeDomainEvents();
        var second = source.TakeDomainEvents();

        // Assert
        first.Should().Equal(new Renamed("a"), new Renamed("b"));
        second.Should().BeEmpty();
        room.DomainEvents.Should().BeEmpty();
    }

    [Fact]
    public void TakeDomainEvents_EventRaisedAfterwards_LeavesTakenSnapshotUnchanged()
    {
        // Arrange
        var room = new Room(Guid.NewGuid());
        room.Record(new Renamed("a"));
        var taken = ((IDomainEventSource)room).TakeDomainEvents();

        // Act
        room.Record(new Renamed("b"));

        // Assert
        taken.Should().Equal(new Renamed("a"));
        room.DomainEvents.Should().Equal(new Renamed("b"));
    }

    [Fact]
    public void TakeDomainEvents_OnAggregateType_IsNotPublic()
    {
        // Arrange
        var type = typeof(AggregateRoot<Guid>);

        // Act
        var method = type.GetMethod(nameof(IDomainEventSource.TakeDomainEvents));

        // Assert
        method.Should().BeNull();
    }

    private sealed record Renamed(string Name) : IDomainEvent;

    private sealed class Room : AggregateRoot<Guid>
    {
        public Room()
        {
        }

        public Room(Guid id) : base(id)
        {
        }

        public void Record(IDomainEvent domainEvent) => Raise(domainEvent);
    }
}
