using static LanguageExt.Prelude;

namespace NEvo.Booking.RoomManagement.Domain;

/// <summary>The name of a hotel. Its id is the one that rooms, reservations and roles use, with or without a name.</summary>
public sealed class Hotel
{
    public const int MaxNameLength = 100;

    private Hotel(Guid id, string name)
    {
        Id = id;
        Name = name;
    }

    public Guid Id { get; private set; }

    public string Name { get; private set; }

    /// <summary>Replaced by every change, so that of two simultaneous writers one can be made to fail.</summary>
    public Guid Version { get; private set; } = Guid.NewGuid();

    public static Either<Refusal, Hotel> Add(Guid id, string name) =>
        id == Guid.Empty
            ? Refusals.HotelMissingId
            : Validate(name).Map(_ => new Hotel(id, name));

    public Either<Refusal, Unit> Rename(string name) =>
        Validate(name).Map(_ =>
        {
            if (name != Name)
            {
                Name = name;
                Version = Guid.NewGuid();
            }

            return unit;
        });

    private static Either<Refusal, Unit> Validate(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return Refusals.HotelInvalidName;
        }

        return name.Length > MaxNameLength ? Refusals.HotelNameTooLong : unit;
    }
}
