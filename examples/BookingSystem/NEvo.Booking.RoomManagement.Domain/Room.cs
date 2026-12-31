using static LanguageExt.Prelude;

namespace NEvo.Booking.RoomManagement.Domain;

public enum RoomStatus
{
    Active,
    Inactive
}

/// <summary>A room of a hotel. An inactive room cannot be changed, and deactivation is final.</summary>
public sealed class Room
{
    public const int MaxNameLength = 100;

    private Room(Guid id, Guid hotelId, string name, int capacity)
    {
        Id = id;
        HotelId = hotelId;
        Name = name;
        Capacity = capacity;
    }

    public Guid Id { get; private set; }

    public Guid HotelId { get; private set; }

    public string Name { get; private set; }

    public int Capacity { get; private set; }

    public RoomStatus Status { get; private set; } = RoomStatus.Active;

    /// <summary>Replaced by every change, so that of two simultaneous writers one can be made to fail.</summary>
    public Guid Version { get; private set; } = Guid.NewGuid();

    public static Either<Refusal, Room> Register(Guid id, Guid hotelId, string name, int capacity) =>
        id == Guid.Empty
            ? Refusals.MissingId
            : Validate(name, capacity).Map(_ => new Room(id, hotelId, name, capacity));

    public Either<Refusal, Unit> Change(string name, int capacity) =>
        EnsureActive()
            .Bind(_ => Validate(name, capacity))
            .Map(_ =>
            {
                if (name != Name || capacity != Capacity)
                {
                    Name = name;
                    Capacity = capacity;
                    Version = Guid.NewGuid();
                }

                return unit;
            });

    public Either<Refusal, Unit> Deactivate() =>
        EnsureActive().Map(_ =>
        {
            Status = RoomStatus.Inactive;
            Version = Guid.NewGuid();
            return unit;
        });

    private Either<Refusal, Unit> EnsureActive() =>
        Status == RoomStatus.Active ? unit : Refusals.RoomInactive;

    private static Either<Refusal, Unit> Validate(string name, int capacity)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return Refusals.InvalidName;
        }

        if (name.Length > MaxNameLength)
        {
            return Refusals.NameTooLong;
        }

        return capacity < 1 ? Refusals.InvalidCapacity : unit;
    }
}
